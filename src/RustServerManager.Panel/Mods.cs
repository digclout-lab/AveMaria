using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <summary>Встановлює uMod (Oxide) з офіційного релізу на GitHub.</summary>
public class OxideService(ConfigStore store, HttpClient http)
{
    const string Api = "https://api.github.com/repos/OxideMod/Oxide.Rust/releases/latest";

    public virtual async Task<(string Version, string Url, string Sha256, DateTime Published)> LatestAsync(CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await http.GetStringAsync(Api, ct));
        var asset = doc.RootElement.GetProperty("assets").EnumerateArray()
            .First(a => a.GetProperty("name").GetString() == "Oxide.Rust.zip");
        return (doc.RootElement.GetProperty("tag_name").GetString()!,
            asset.GetProperty("browser_download_url").GetString()!,
            asset.GetProperty("digest").GetString()!.Replace("sha256:", ""),
            doc.RootElement.GetProperty("published_at").GetDateTime());
    }

    public virtual async Task<string> InstallAsync(string dir, CancellationToken ct)
    {
        var (version, url, sha, _) = await LatestAsync(ct);
        var cached = Path.Combine(store.CacheDir, $"oxide-{sha}.zip");
        if (!File.Exists(cached))
        {
            var bytes = await http.GetByteArrayAsync(url, ct);
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != sha)
                throw new PanelException("Контрольна сума uMod не збігається. Файл не встановлено.");
            await File.WriteAllBytesAsync(cached + ".tmp", bytes, ct);
            File.Move(cached + ".tmp", cached, true);
        }
        ZipFile.ExtractToDirectory(cached, dir, true);
        Directory.CreateDirectory(Path.Combine(dir, "oxide", "plugins"));
        return version;
    }

    public static void RemoveFiles(string dir)
    {
        var managed = Path.Combine(dir, "RustDedicated_Data", "Managed");
        if (!Directory.Exists(managed)) return;
        foreach (var f in Directory.GetFiles(managed, "Oxide.*")) File.Delete(f);
    }
}

public record PluginInfo(string Name, string Title, string Author, string Version, bool Enabled);
public record UmodPlugin(string Name, string Slug, string Title, string Description, string Author, string Version, string Downloads, string Url);

/// <summary>Плагіни одного сервера та пошук на umod.org.</summary>
public partial class PluginService(HttpClient http)
{
    const int MaxSize = 5 * 1024 * 1024;

    static string Enabled(string dir) => Path.Combine(dir, "oxide", "plugins");
    static string Disabled(string dir) => Path.Combine(dir, "oxide", "plugins-disabled");
    static string ConfigFile(string dir, string name) => Path.Combine(dir, "oxide", "config", Check(name) + ".json");

    static string Check(string name) => NamePattern().IsMatch(name)
        ? name : throw new PanelException("Імʼя плагіна може містити лише латинські літери, цифри та _.");

    public List<PluginInfo> List(string dir) =>
        new[] { (Dir: Enabled(dir), On: true), (Dir: Disabled(dir), On: false) }
            .Where(x => Directory.Exists(x.Dir))
            .SelectMany(x => Directory.GetFiles(x.Dir, "*.cs").Select(f => Read(dir, f, x.On)))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

    static PluginInfo Read(string dir, string file, bool enabled)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var m = InfoAttribute().Match(File.ReadAllText(file));
        return m.Success
            ? new(name, m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, enabled)
            : new(name, name, "", "", enabled);
    }

    public void Save(string dir, string fileName, byte[] content)
    {
        if (!fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) throw new PanelException("Плагін uMod має бути файлом .cs.");
        var name = Check(fileName[..^3]);
        if (content.Length is 0 or > MaxSize) throw new PanelException("Файл порожній або більший за 5 МБ.");
        // Вимкнений плагін після оновлення лишається вимкненим.
        var target = File.Exists(Path.Combine(Disabled(dir), name + ".cs")) ? Disabled(dir) : Enabled(dir);
        Directory.CreateDirectory(target);
        File.WriteAllBytes(Path.Combine(target, name + ".cs"), content);
    }

    public void SetEnabled(string dir, string name, bool enabled)
    {
        var (from, to) = enabled ? (Disabled(dir), Enabled(dir)) : (Enabled(dir), Disabled(dir));
        var source = Path.Combine(from, Check(name) + ".cs");
        if (!File.Exists(source)) throw new PanelException("Плагін не знайдено. Оновіть список.");
        Directory.CreateDirectory(to);
        File.Move(source, Path.Combine(to, name + ".cs"), true);
    }

    public void Delete(string dir, string name)
    {
        Check(name);
        foreach (var d in new[] { Enabled(dir), Disabled(dir) })
            if (Directory.Exists(d)) File.Delete(Path.Combine(d, name + ".cs"));
    }

    public string ReadConfig(string dir, string name) => File.Exists(ConfigFile(dir, name))
        ? File.ReadAllText(ConfigFile(dir, name))
        : throw new PanelException("Плагін ще не створив конфіг. Він зʼявиться після першого запуску.");

    public void WriteConfig(string dir, string name, string json)
    {
        CheckJson(json);
        var path = ConfigFile(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    internal static void CheckJson(string json)
    {
        try { using var _ = JsonDocument.Parse(json, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException e) { throw new PanelException($"Помилка в JSON, рядок {e.LineNumber + 1}. Конфіг не збережено."); }
    }

    public async Task<object> SearchAsync(string query, int page, CancellationToken ct)
    {
        var url = $"https://umod.org/plugins/search.json?query={Uri.EscapeDataString(query)}&page={page}&sort=downloads&sortdir=desc&categories%5B%5D=rust";
        using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
        var root = doc.RootElement;
        var items = root.GetProperty("data").EnumerateArray().Select(p => new UmodPlugin(
            Str(p, "name"), Str(p, "slug"), Str(p, "title"), Str(p, "description"), Str(p, "author"),
            Str(p, "latest_release_version"), Str(p, "downloads_shortened"), Str(p, "url"))).ToList();
        var lastPage = root.TryGetProperty("last_page", out var l) && l.TryGetInt32(out var n) ? n : page;
        return new { items, page, lastPage };
    }

    public async Task<string> InstallFromUmodAsync(string dir, string slug, CancellationToken ct)
    {
        if (!SlugPattern().IsMatch(slug)) throw new PanelException("Невідомий плагін.");
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://umod.org/plugins/{slug}.json", ct));
        var name = Check(Str(doc.RootElement, "name"));
        var bytes = await http.GetByteArrayAsync($"https://umod.org/plugins/{name}.cs", ct);
        if (!Convert.ToHexStringLower(SHA1.HashData(bytes)).Equals(Str(doc.RootElement, "latest_release_version_checksum"), StringComparison.OrdinalIgnoreCase))
            throw new PanelException("Контрольна сума плагіна не збігається. Файл не встановлено.");
        Save(dir, name + ".cs", bytes);
        return name;
    }

    static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    [GeneratedRegex(@"^[A-Za-z0-9_]{1,100}\z")] private static partial Regex NamePattern();
    [GeneratedRegex(@"^[a-z0-9-]{1,120}\z")] private static partial Regex SlugPattern();
    [GeneratedRegex("""\[\s*Info\s*\(\s*"([^"]*)"\s*,\s*"([^"]*)"\s*,\s*"([^"]*)"\s*\)""")] private static partial Regex InfoAttribute();
}
