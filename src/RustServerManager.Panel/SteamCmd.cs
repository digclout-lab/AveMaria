using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <summary>Версія Rust у Steam. Номер збірки зростає з кожним оновленням.</summary>
public record RustBuild(long Id, DateTime Released);

/// <summary>Завантажує SteamCMD і встановлює через нього сервер Rust.</summary>
public partial class SteamCmd(ConfigStore store, HttpClient http)
{
    const string Url = "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip";
    const string RustAppId = "258550";
    const string SuccessText = $"Success! App '{RustAppId}'";
    static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public virtual async Task InstallAsync(string dir, ConsoleLog log, Action<string> activity, CancellationToken ct)
    {
        if (!OneAtATime.Wait(0, ct))
        {
            activity("У черзі: SteamCMD зайнятий іншим сервером");
            await OneAtATime.WaitAsync(ct);
        }
        try
        {
            var exe = await ExeAsync(activity, ct);
            activity("Підключення до Steam");
            Directory.CreateDirectory(dir);
            // Перший запуск SteamCMD оновлює сам себе і часто завершується з помилкою, тому пробуємо тричі.
            for (var attempt = 1; ; attempt++)
            {
                if (await RunAsync(exe, dir, log, activity, ct)) return;
                if (attempt == 3) throw new PanelException("SteamCMD не зміг завантажити сервер. Причина в рядках вище.");
                log.Add("panel", "SteamCMD не завершив роботу, пробую ще раз.");
            }
        }
        finally { OneAtATime.Release(); }
    }

    async Task<string> ExeAsync(Action<string>? activity, CancellationToken ct)
    {
        var exe = Path.Combine(store.SteamDir, "steamcmd.exe");
        if (File.Exists(exe)) return exe;
        activity?.Invoke("Завантаження SteamCMD");
        await using var zip = new MemoryStream(await http.GetByteArrayAsync(Url, ct));
        ZipFile.ExtractToDirectory(zip, store.SteamDir, true);
        return exe;
    }

    /// <summary>Питає у Steam останню публічну версію Rust, нічого не завантажуючи. wait: скільки чекати, доки SteamCMD звільниться.</summary>
    public virtual async Task<RustBuild> LatestAsync(TimeSpan wait, CancellationToken ct)
    {
        if (!await OneAtATime.WaitAsync(wait, ct)) throw new PanelException("SteamCMD зараз зайнятий іншим сервером. Спробуйте пізніше.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(4));
        try
        {
            var exe = await ExeAsync(null, limit.Token);
            // Перший запуск SteamCMD лише оновлює сам себе, тому пробуємо тричі.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                // Без цього SteamCMD може показати стару версію зі свого кешу.
                try { if (Directory.Exists(Path.Combine(store.SteamDir, "appcache"))) Directory.Delete(Path.Combine(store.SteamDir, "appcache"), true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                if (ParseLatest(await OutputAsync(exe, limit.Token)) is { } build) return build;
            }
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested) { }
        finally { OneAtATime.Release(); }
        throw new PanelException("Steam не відповів, тому останню версію Rust не визначено. Перевірте інтернет і спробуйте ще раз.");
    }

    static async Task<string> OutputAsync(string exe, CancellationToken ct)
    {
        var info = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardInput = true
        };
        foreach (var a in new[] { "+login", "anonymous", "+app_info_update", "1", "+app_info_print", RustAppId, "+quit" }) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.StandardInput.Close();
        try
        {
            var text = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            return text;
        }
        catch (OperationCanceledException) { p.Kill(true); throw; }
    }

    /// <summary>Знаходить гілку public у відповіді app_info_print. null: Steam не дав відповіді.</summary>
    public static RustBuild? ParseLatest(string text)
    {
        var at = text.IndexOf("\"branches\"", StringComparison.Ordinal);
        if (at < 0 || PublicBranch().Match(text, at) is not { Success: true } branch) return null;
        return Number(branch.Value, "buildid") is { } id && Number(branch.Value, "timeupdated") is { } time
            ? new(id, DateTimeOffset.FromUnixTimeSeconds(time).UtcDateTime) : null;
    }

    static long? Number(string vdf, string key) =>
        Regex.Match(vdf, $"\"{key}\"\\s+\"(\\d{{1,18}})\"") is { Success: true } m ? long.Parse(m.Groups[1].Value) : null;

    static string Manifest(string dir)
    {
        try { return File.ReadAllText(Path.Combine(dir, "steamapps", $"appmanifest_{RustAppId}.acf")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Встановлена збірка. null: невідомо, файли потрапили сюди не через SteamCMD.</summary>
    public static long? InstalledBuild(string dir) => Number(Manifest(dir), "buildid") is { } id and > 0 ? id : null;
    public static long? InstalledSize(string dir) => Number(Manifest(dir), "SizeOnDisk");
    /// <summary>Оновлення обірвалося: частина файлів може бути стара, частина нова. 4: усе встановлено, 6: те саме, але є новіша версія.</summary>
    public static bool IsPartial(string dir) => Number(Manifest(dir), "StateFlags") is { } flags && flags is not (4 or 6);

    static async Task<bool> RunAsync(string exe, string dir, ConsoleLog log, Action<string> activity, CancellationToken ct)
    {
        var info = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardInput = true
        };
        foreach (var a in new[] { "+force_install_dir", dir, "+login", "anonymous", "+app_update", RustAppId, "validate", "+quit" })
            info.ArgumentList.Add(a);
        // Коли вивід перенаправлено, SteamCMD віддає його великими шматками, тому хід читаємо з його журналу.
        var journal = Path.Combine(Path.GetDirectoryName(exe)!, "logs", "console_log.txt");
        var offset = File.Exists(journal) ? new FileInfo(journal).Length : 0;
        using var p = Process.Start(info)!;
        p.StandardInput.Close();
        var output = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
        bool success = false, seen = false;
        try
        {
            for (var done = false; !done;)
            {
                done = p.HasExited; // після виходу читаємо журнал ще раз, до кінця
                if (!done) await Task.Delay(500, ct);
                foreach (var line in ReadNew(journal, ref offset)) { seen = true; Handle(line); }
            }
        }
        catch (OperationCanceledException) { p.Kill(true); throw; }
        var text = await output;
        if (!seen) foreach (var line in text.Split('\n')) Handle(line);
        return success || text.Contains(SuccessText);

        void Handle(string raw)
        {
            var line = Timestamp().Replace(raw, "").Trim();
            if (line.Length == 0) return;
            if (line.Contains(SuccessText)) success = true;
            var m = Progress().Match(line);
            if (!m.Success) { log.Add("log", line); return; }
            var title = line.Contains("downloading") ? "Завантаження Rust" : line.Contains("verifying") ? "Перевірка файлів" : "Підготовка файлів";
            activity($"{title}: {m.Groups[1].Value}%");
        }
    }

    /// <summary>Повертає повні рядки, що зʼявилися у файлі після offset.</summary>
    public static List<string> ReadNew(string path, ref long offset)
    {
        if (!File.Exists(path)) return [];
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length < offset) offset = 0; // журнал почато заново
            f.Position = offset;
            var bytes = new byte[f.Length - offset];
            var count = f.ReadAtLeast(bytes, bytes.Length, false);
            var end = Array.LastIndexOf(bytes, (byte)'\n', Math.Max(0, count - 1), count) + 1;
            offset += end;
            return end == 0 ? [] : [.. Encoding.UTF8.GetString(bytes, 0, end - 1).Split('\n')];
        }
        catch (IOException) { return []; } // файл зайнятий, прочитаємо наступного разу
    }

    [GeneratedRegex(@"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\]\s*")] private static partial Regex Timestamp();
    [GeneratedRegex("""\"public\"\s*\{[^{}]*\}""")] private static partial Regex PublicBranch();
    [GeneratedRegex(@"progress: (\d+[.,]\d+)")] private static partial Regex Progress();
}
