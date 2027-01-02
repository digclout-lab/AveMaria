using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

public record GitHubAsset(long Id, string Name, string Url, string? Sha256);
public record GitHubRelease(string Tag, string Notes, string Page, List<GitHubAsset> Assets);

/// <summary>Останні випуски відкритих репозиторіїв GitHub.</summary>
public partial class GitHubReleases(HttpClient http, IConfiguration config)
{
    /// <summary>GitHub дозволяє 60 запитів на годину без входу, тому відповіді памʼятаємо.</summary>
    static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(15);
    readonly ConcurrentDictionary<string, (DateTime At, GitHubRelease Release)> _cache = new(StringComparer.OrdinalIgnoreCase);
    readonly string _api = config["GitHubApi"] ?? "https://api.github.com";

    /// <summary>Приймає «власник/назва» або посилання на репозиторій.</summary>
    public static string ParseRepo(string text)
    {
        var m = RepoPattern().Match(text.Trim());
        return m.Success ? $"{m.Groups[1].Value}/{m.Groups[2].Value}"
            : throw new PanelException("Вкажіть репозиторій GitHub: власник/назва або посилання на нього.");
    }

    public async Task<GitHubRelease> LatestAsync(string repo, bool fresh, CancellationToken ct)
    {
        if (!fresh && _cache.TryGetValue(repo, out var known) && DateTime.UtcNow - known.At < KeepFor) return known.Release;
        using var response = await http.GetAsync($"{_api}/repos/{repo}/releases/latest", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) throw new PanelException($"Репозиторій {repo} не знайдено або в ньому ще немає випусків.");
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new PanelException("GitHub тимчасово обмежив кількість запитів. Спробуйте за годину.");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        var release = new GitHubRelease(Str(root, "tag_name"), Str(root, "body"), Str(root, "html_url"),
            root.GetProperty("assets").EnumerateArray().Select(a => new GitHubAsset(a.GetProperty("id").GetInt64(), Str(a, "name"), Str(a, "browser_download_url"),
                Str(a, "digest") is var d && d.StartsWith("sha256:") ? d[7..] : null)).ToList());
        _cache[repo] = (DateTime.UtcNow, release);
        return release;
    }

    public async Task<byte[]> DownloadAsync(GitHubAsset asset, CancellationToken ct)
    {
        var bytes = await http.GetByteArrayAsync(asset.Url, ct);
        if (asset.Sha256 is { } sha && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase))
            throw new PanelException("Контрольна сума файлу з GitHub не збігається. Файл не встановлено.");
        return bytes;
    }

    static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    [GeneratedRegex(@"^(?:https?://(?:www\.)?github\.com/)?([A-Za-z0-9][A-Za-z0-9-]{0,38})/([A-Za-z0-9._-]{1,100}?)(?:\.git)?(?:/.*)?\z")]
    private static partial Regex RepoPattern();
}
