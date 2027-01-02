namespace RustServerManager.Panel;

public record HarmonyConfig(IReadOnlyList<string> Files, string File, string Text);

/// <summary>
/// Файли налаштувань Harmony-модів: усі .json у теці HarmonyConfig/[мод] і HarmonyConfig/[мод].json.
/// Головний файл config.json іде першим.
/// </summary>
public static class HarmonyConfigs
{
    /// <summary>Імʼя для показу → повний шлях. Змінити можна лише файл із цього списку.</summary>
    static Dictionary<string, string> Files(string dir, string name)
    {
        HarmonyMods.Check(name);
        var root = Path.Combine(dir, "HarmonyConfig");
        var folder = Path.Combine(root, name);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(folder))
            foreach (var f in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories)
                .OrderBy(f => !Path.GetRelativePath(folder, f).Equals("config.json", StringComparison.OrdinalIgnoreCase))
                .ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
                files[Path.GetRelativePath(folder, f).Replace('\\', '/')] = f;
        var single = Path.Combine(root, name + ".json");
        if (File.Exists(single)) files.TryAdd(name + ".json", single);
        return files;
    }

    public static HarmonyConfig Read(string dir, string name, string? file)
    {
        var files = Files(dir, name);
        if (files.Count == 0) throw new PanelException("Мод ще не створив налаштувань. Вони зʼявляться після першого запуску сервера з цим модом.");
        file ??= files.Keys.First();
        return new([.. files.Keys], file, File.ReadAllText(PathOf(files, file)));
    }

    /// <summary>Повертає true, якщо мод одразу перезавантажено з новими налаштуваннями.</summary>
    public static async Task<bool> SaveAsync(ServerInstance server, string name, string file, string text)
    {
        var path = PathOf(Files(server.Dir, name), file);
        PluginService.CheckJson(text);
        var live = HarmonyMods.IsLive(server, name);
        // Мод може записати свої дані під час вивантаження, тому файл змінюється вже після нього.
        if (live) await server.CommandAsync($"harmony.unload {name}");
        try { await File.WriteAllTextAsync(path, text); }
        finally { if (live) await HarmonyMods.LoadAsync(server, name, "Налаштування збережено, але Rust не підключив мод. Причина в консолі."); }
        return live;
    }

    static string PathOf(Dictionary<string, string> files, string file) =>
        files.GetValueOrDefault(file) ?? throw new PanelException("Файл не знайдено. Оновіть список.");
}
