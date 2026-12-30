using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace AveMaria.Panel;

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
            var exe = Path.Combine(store.SteamDir, "steamcmd.exe");
            if (!File.Exists(exe))
            {
                activity("Завантаження SteamCMD");
                await using var zip = new MemoryStream(await http.GetByteArrayAsync(Url, ct));
                ZipFile.ExtractToDirectory(zip, store.SteamDir, true);
            }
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
    [GeneratedRegex(@"progress: (\d+[.,]\d+)")] private static partial Regex Progress();
}
