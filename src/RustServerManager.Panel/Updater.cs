using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;

namespace RustServerManager.Panel;

public record PanelUpdate(string Current, string Repo, string? Latest, bool Available, string? Notes, string? Page, string? Failed);

/// <summary>
/// Оновлює саму панель з GitHub. Працюючу програму замінити не можна, тому нова версія
/// запускається з тимчасової теки, чекає, доки стара закриється, копіює себе на її місце і запускає звідти.
/// Сервери Rust тим часом працюють далі.
/// </summary>
public class Updater(GitHubReleases github, ConfigStore store, ServerManager servers, IHostApplicationLifetime lifetime)
{
    public const string ApplyFlag = "--apply-update";
    const string Package = "RustServerManagerPRO-win-x64.zip";
    const string Exe = "RustServerManagerPRO.exe";

    static readonly Assembly Self = typeof(Updater).Assembly;
    public static Version Current { get; } = Self.GetName().Version!;
    public static string Repo { get; } = Self.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateRepo")?.Value ?? "";

    string WorkDir => Path.Combine(store.Root, "update");
    string FailedPath => Path.Combine(store.Root, "update-error.txt");
    int _busy;

    public async Task<PanelUpdate> CheckAsync(bool fresh, CancellationToken ct)
    {
        var failed = File.Exists(FailedPath) ? await File.ReadAllTextAsync(FailedPath, ct) : null;
        if (Repo == "") return new(Current.ToString(3), "", null, false, null, null, failed);
        var release = await github.LatestAsync(Repo, fresh, ct);
        var latest = Parse(release.Tag);
        return new(Current.ToString(3), Repo, latest?.ToString(3), latest > Current && Asset(release) is not null, release.Notes, release.Page, failed);
    }

    static Version? Parse(string tag) => Version.TryParse(tag.TrimStart('v'), out var v)
        ? new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)) : null;
    static GitHubAsset? Asset(GitHubRelease r) => r.Assets.FirstOrDefault(a => a.Name == Package);

    public async Task StartAsync(CancellationToken ct)
    {
        if (Repo == "" || !File.Exists(Path.Combine(AppContext.BaseDirectory, Exe)))
            throw new PanelException("Ця збірка панелі не оновлюється сама.");
        if (servers.All.Any(s => s.State == ServerState.Installing)) throw new PanelException("Дочекайтеся, доки завершиться встановлення на серверах.");
        if (Interlocked.Exchange(ref _busy, 1) == 1) throw new PanelException("Оновлення вже триває.");
        try
        {
            var release = await github.LatestAsync(Repo, true, ct);
            if (Asset(release) is not { } asset || !(Parse(release.Tag) > Current)) throw new PanelException("Нової версії немає.");
            if (asset.Sha256 is null) throw new PanelException("GitHub не повідомив контрольну суму оновлення. Файл не встановлено.");
            var bytes = await github.DownloadAsync(asset, ct);

            if (Directory.Exists(WorkDir)) Directory.Delete(WorkDir, true);
            var fresh = Path.Combine(WorkDir, "new");
            ZipFile.ExtractToDirectory(new MemoryStream(bytes), fresh);
            if (!File.Exists(Path.Combine(fresh, Exe))) throw new PanelException("В оновленні немає файлу RustServerManagerPRO.exe.");
            File.Delete(FailedPath);

            var info = new ProcessStartInfo(Path.Combine(fresh, Exe)) { UseShellExecute = false };
            foreach (var a in new[] { ApplyFlag, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), $"{Environment.ProcessId}", FailedPath }
                .Concat(Environment.GetCommandLineArgs().Skip(1))) info.ArgumentList.Add(a);
            Process.Start(info)!.Dispose();
        }
        catch { _busy = 0; throw; }
        // Спершу віддаємо відповідь браузеру.
        _ = Task.Delay(500, CancellationToken.None).ContinueWith(_ => lifetime.StopApplication(), TaskScheduler.Default);
    }

    /// <summary>Прибирає файли попереднього оновлення.</summary>
    public void CleanUp() => _ = Task.Run(async () =>
    {
        for (var i = 0; i < 20 && Directory.Exists(WorkDir); i++)
        {
            try { Directory.Delete(WorkDir, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(1000); }
        }
    });

    // ---- Виконує нова версія з тимчасової теки ----

    public static void Apply(string[] args)
    {
        var (target, pid, failedPath) = (args[1], int.Parse(args[2]), args[3]);
        try { using var old = Process.GetProcessById(pid); old.WaitForExit(TimeSpan.FromSeconds(60)); }
        catch (ArgumentException) { /* уже закрилася */ }

        var source = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        try { Replace(source, target, Path.Combine(Path.GetDirectoryName(source)!, "backup")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { File.WriteAllText(failedPath, e.Message); }

        var info = new ProcessStartInfo(Path.Combine(target, Exe)) { UseShellExecute = false };
        foreach (var a in args.Skip(4)) info.ArgumentList.Add(a);
        // Сторінка панелі вже відкрита в браузері.
        if (args is not [.., "--OpenBrowser", "false"]) { info.ArgumentList.Add("--OpenBrowser"); info.ArgumentList.Add("false"); }
        Process.Start(info)?.Dispose();
    }

    /// <summary>Копіює файли нової версії. Якщо щось пішло не так, повертає всі старі.</summary>
    public static void Replace(string source, string target, string backup)
    {
        var done = new List<(string To, string? Saved)>();
        try
        {
            foreach (var from in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, from);
                var to = Path.Combine(target, relative);
                if (relative == "appsettings.json" && File.Exists(to)) continue; // там може бути порт, який змінила людина
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                string? saved = null;
                if (File.Exists(to))
                {
                    saved = Path.Combine(backup, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                    Retry(() => File.Move(to, saved, true));
                }
                done.Add((to, saved));
                Retry(() => File.Copy(from, to, true));
            }
        }
        catch
        {
            foreach (var (to, saved) in done)
                if (saved is null) File.Delete(to); else File.Move(saved, to, true);
            throw;
        }
    }

    /// <summary>Антивірус може на мить зайняти файл.</summary>
    static void Retry(Action action)
    {
        for (var i = 0; ; i++)
        {
            try { action(); return; }
            catch (Exception e) when (i < 10 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(500); }
        }
    }
}
