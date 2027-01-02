using System.Text.Json;

namespace RustServerManager.Panel;

/// <summary>Шляхи до даних панелі та збереження конфігурацій.</summary>
public class ConfigStore
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    readonly Lock _lock = new();

    public string Root { get; }
    public string ConfigDir => Path.Combine(Root, "config");
    public string CacheDir => Path.Combine(Root, "cache");
    public string SteamDir => Path.Combine(Root, "steamcmd");
    public string ServerDir(string id) => Path.Combine(Root, "servers", id);

    public ConfigStore(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(ConfigDir);
        Directory.CreateDirectory(CacheDir);
        Directory.CreateDirectory(Path.Combine(Root, "servers"));
    }

    public List<ServerConfig> LoadAll() => Directory.GetFiles(ConfigDir, "*.json")
        .Select(f => JsonSerializer.Deserialize<ServerConfig>(File.ReadAllText(f))
            ?? throw new InvalidDataException($"Пошкоджений файл {f}"))
        .ToList();

    public void Save(ServerConfig c)
    {
        lock (_lock)
        {
            var path = Path.Combine(ConfigDir, c.Id + ".json");
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(c, Json));
            File.Move(path + ".tmp", path, true);
        }
    }

    public void Delete(string id) => File.Delete(Path.Combine(ConfigDir, id + ".json"));
}
