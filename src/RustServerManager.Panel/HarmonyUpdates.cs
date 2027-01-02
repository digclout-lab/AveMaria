using System.Security.Cryptography;
using System.Text.Json;

namespace RustServerManager.Panel;

public record ModUpdate(string Name, string Repo, string? Version, bool Available, string? Error);
/// <param name="Choices">Файли .dll випуску, якщо їх кілька і потрібно вибрати.</param>
public record ModInstall(string? Name, bool Live, List<string>? Choices);

/// <summary>Встановлює й оновлює Harmony-моди з випусків GitHub. Для кожного мода сервер памʼятає його репозиторій.</summary>
public class HarmonyUpdates(GitHubReleases github, ConfigStore store)
{
    static readonly Lock FileLock = new();
    static string SourcesPath(string dir) => Path.Combine(dir, "HarmonyMods-sources.json");

    static Dictionary<string, string> Sources(string dir) => File.Exists(SourcesPath(dir))
        ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SourcesPath(dir)))! : [];

    static void Link(string dir, string name, string? repo)
    {
        lock (FileLock)
        {
            var all = Sources(dir);
            if (repo is null) all.Remove(name); else all[name] = repo;
            File.WriteAllText(SourcesPath(dir), JsonSerializer.Serialize(all));
        }
    }

    public async Task<ModUpdate[]> CheckAsync(ServerInstance server, bool fresh, CancellationToken ct)
    {
        var sources = Sources(server.Dir);
        var mods = HarmonyMods.List(server.Dir).Where(m => sources.ContainsKey(m.Name)).DistinctBy(m => m.Name).ToList();
        // Один запит на репозиторій, скільки б модів із нього не було.
        var releases = mods.Select(m => sources[m.Name]).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(r => r, r => github.LatestAsync(r, fresh, ct), StringComparer.OrdinalIgnoreCase);
        return await Task.WhenAll(mods.Select(async m =>
        {
            var repo = sources[m.Name];
            try
            {
                var latest = await DownloadAsync(Find(await releases[repo], m.Name + ".dll", repo), ct);
                var version = HarmonyMods.VersionOf(latest);
                return new ModUpdate(m.Name, repo, version, IsNewer(version, latest, m.Version, HarmonyMods.Read(server.Dir, m.Name)), null);
            }
            catch (Exception e) when (e is PanelException or HttpRequestException)
            {
                return new ModUpdate(m.Name, repo, null, false, e is PanelException ? e.Message : "Не вдалося звʼязатися з GitHub.");
            }
        }));
    }

    /// <summary>Старішу версію не пропонуємо. Та сама версія з іншим вмістом: автор не змінив номер.</summary>
    static bool IsNewer(string version, byte[] latest, string installedVersion, byte[] installed) =>
        Version.TryParse(version, out var a) && Version.TryParse(installedVersion, out var b)
            ? a > b || a == b && !latest.AsSpan().SequenceEqual(installed)
            : !latest.AsSpan().SequenceEqual(installed);

    /// <param name="fresh">false: випуск щойно показали людині, тож нового запиту до GitHub (їх 60 на годину) не треба.</param>
    public async Task<ModInstall> InstallAsync(ServerInstance server, string repoText, string? file, CancellationToken ct, bool fresh = true)
    {
        var repo = GitHubReleases.ParseRepo(repoText);
        var release = await github.LatestAsync(repo, fresh, ct);
        if (file is null)
        {
            var choices = release.Assets.Select(a => a.Name).Where(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToList();
            if (choices.Count == 0) throw new PanelException($"В останньому випуску {repo} немає файлів .dll.");
            if (choices.Count > 1) return new(null, false, choices);
            file = choices[0];
        }
        var asset = Find(release, file, repo);
        var name = Path.GetFileNameWithoutExtension(asset.Name);
        var content = await DownloadAsync(asset, ct);
        try { return new(name, await HarmonyMods.SaveAsync(server, asset.Name, content), null); }
        // Файл може бути збережено, навіть якщо Rust не зміг його підключити.
        finally { if (HarmonyMods.Exists(server.Dir, name)) Link(server.Dir, name, repo); }
    }

    public Task<ModInstall> UpdateAsync(ServerInstance server, string name, CancellationToken ct) =>
        Sources(server.Dir).TryGetValue(name, out var repo) ? InstallAsync(server, repo, name + ".dll", ct)
            : throw new PanelException("Спершу вкажіть репозиторій GitHub для цього мода.");

    /// <summary>Привʼязує встановлений мод до репозиторію. Порожній рядок прибирає звʼязок.</summary>
    public async Task SetSourceAsync(ServerInstance server, string name, string repoText, CancellationToken ct)
    {
        if (!HarmonyMods.Exists(server.Dir, name)) throw new PanelException("Мод не знайдено. Оновіть список.");
        if (string.IsNullOrWhiteSpace(repoText)) { Link(server.Dir, name, null); return; }
        var repo = GitHubReleases.ParseRepo(repoText);
        Find(await github.LatestAsync(repo, true, ct), name + ".dll", repo);
        Link(server.Dir, name, repo);
    }

    static GitHubAsset Find(GitHubRelease release, string file, string repo) =>
        release.Assets.FirstOrDefault(a => a.Name.Equals(file, StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            ?? throw new PanelException($"В останньому випуску {repo} немає файлу {file}.");

    async Task<byte[]> DownloadAsync(GitHubAsset asset, CancellationToken ct)
    {
        // Новий файл на GitHub завжди має новий номер, тому кеш не застаріває.
        var cached = Path.Combine(store.CacheDir, $"github-{asset.Id}.dll");
        if (File.Exists(cached)) return await File.ReadAllBytesAsync(cached, ct);
        var bytes = await github.DownloadAsync(asset, ct);
        var temp = $"{cached}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temp, bytes, ct);
        File.Move(temp, cached, true);
        return bytes;
    }
}
