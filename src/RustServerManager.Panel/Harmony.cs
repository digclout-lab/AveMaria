using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <param name="IsMod">false: допоміжна бібліотека, сама гру не змінює.</param>
public record HarmonyMod(string Name, string Version, bool Enabled, bool IsMod);

/// <summary>
/// Harmony-моди (.dll). Rust сам завантажує їх із теки HarmonyMods під час запуску,
/// а на працюючому сервері їх підключають команди harmony.load і harmony.unload.
/// </summary>
public static partial class HarmonyMods
{
    const int MaxSize = 20 * 1024 * 1024;

    static string Enabled(string dir) => Path.Combine(dir, "HarmonyMods");
    static string Disabled(string dir) => Path.Combine(dir, "HarmonyMods-disabled");

    internal static string Check(string name) => NamePattern().IsMatch(name)
        ? name : throw new PanelException("Імʼя мода може містити лише латинські літери, цифри, крапку, дефіс та _.");

    public static List<HarmonyMod> List(string dir) =>
        new[] { (Dir: Enabled(dir), On: true), (Dir: Disabled(dir), On: false) }
            .Where(x => Directory.Exists(x.Dir))
            .SelectMany(x => Directory.GetFiles(x.Dir, "*.dll").Select(f =>
            {
                var info = Inspect(File.ReadAllBytes(f));
                return new HarmonyMod(Path.GetFileNameWithoutExtension(f), info?.Version ?? "", x.On, info?.IsMod ?? false);
            }))
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();

    static string? Find(string dir, string name) => new[] { Enabled(dir), Disabled(dir) }
        .Select(d => Path.Combine(d, Check(name) + ".dll")).FirstOrDefault(File.Exists);
    public static bool Exists(string dir, string name) => Find(dir, name) is not null;
    public static byte[] Read(string dir, string name) => File.ReadAllBytes(Find(dir, name) ?? throw new PanelException("Мод не знайдено. Оновіть список."));
    public static string VersionOf(byte[] content) =>
        (Inspect(content) ?? throw new PanelException("Це не збірка .NET, тому Rust не зможе її завантажити.")).Version;

    /// <summary>Повертає true, якщо мод одразу підключено до працюючого сервера.</summary>
    public static async Task<bool> SaveAsync(ServerInstance server, string fileName, byte[] content)
    {
        RequireInstalled(server);
        if (!fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) throw new PanelException("Harmony-мод має бути файлом .dll.");
        var name = Check(fileName[..^4]);
        if (content.Length is 0 or > MaxSize) throw new PanelException("Файл порожній або більший за 20 МБ.");
        var info = Inspect(content) ?? throw new PanelException("Це не збірка .NET, тому Rust не зможе її завантажити.");

        // Вимкнений мод після оновлення лишається вимкненим.
        var off = File.Exists(Path.Combine(Disabled(server.Dir), name + ".dll"));
        var folder = off ? Disabled(server.Dir) : Enabled(server.Dir);
        var path = Path.Combine(folder, name + ".dll");
        Directory.CreateDirectory(folder);
        var live = !off && info.IsMod && server.State == ServerState.Running;
        await File.WriteAllBytesAsync(path, content);
        if (live) await LoadAsync(server, name);
        return live;
    }

    public static async Task<bool> SetEnabledAsync(ServerInstance server, string name, bool enabled)
    {
        RequireInstalled(server);
        var (from, to) = enabled ? (Disabled(server.Dir), Enabled(server.Dir)) : (Enabled(server.Dir), Disabled(server.Dir));
        var source = Path.Combine(from, Check(name) + ".dll");
        if (!File.Exists(source)) throw new PanelException("Мод не знайдено. Оновіть список.");
        var live = server.State == ServerState.Running && Inspect(File.ReadAllBytes(source)) is { IsMod: true };
        if (live && !enabled) await server.CommandAsync($"harmony.unload {name}");
        Directory.CreateDirectory(to);
        File.Move(source, Path.Combine(to, name + ".dll"), true);
        if (live && enabled) await LoadAsync(server, name);
        return live;
    }

    /// <summary>Гра сама вивантажує стару копію мода перед завантаженням.</summary>
    public static async Task ReloadAsync(ServerInstance server, string name)
    {
        if (!IsLive(server, name))
            throw new PanelException("Перезавантажити можна лише ввімкнений мод, коли сервер працює.");
        await LoadAsync(server, name);
    }

    /// <summary>Мод увімкнено, і сервер працює.</summary>
    internal static bool IsLive(ServerInstance server, string name)
    {
        var path = Path.Combine(Enabled(server.Dir), Check(name) + ".dll");
        return server.State == ServerState.Running && File.Exists(path) && Inspect(File.ReadAllBytes(path)) is { IsMod: true };
    }

    public static async Task DeleteAsync(ServerInstance server, string name)
    {
        var path = Path.Combine(Enabled(server.Dir), Check(name) + ".dll");
        if (File.Exists(path))
        {
            if (server.State == ServerState.Running && Inspect(File.ReadAllBytes(path)) is { IsMod: true })
                await server.CommandAsync($"harmony.unload {name}");
            File.Delete(path);
        }
        var off = Path.Combine(Disabled(server.Dir), name + ".dll");
        if (File.Exists(off)) File.Delete(off);
    }

    /// <summary>Підключає мод (стару версію гра вивантажує сама) і чекає на підтвердження в журналі.</summary>
    internal static async Task LoadAsync(ServerInstance server, string name, string? failure = null)
    {
        var before = server.Log.Snapshot().LastOrDefault()?.Seq ?? 0;
        await server.CommandAsync($"harmony.load {name}");
        for (var i = 0; i < 150; i++) // до 15 секунд: великі моди на завантаженому сервері підключаються довго
        {
            var lines = server.Log.Snapshot().Where(l => l.Seq > before && l.Kind == "log" && l.Text.Contains("[HarmonyLoader")).ToList();
            if (lines.Any(l => l.Text.Contains("Failed to"))) break;
            if (lines.Any(l => l.Text.Contains("Loaded harmony mod") && l.Text.Contains(name))) return;
            await Task.Delay(100);
        }
        throw new PanelException(failure ?? $"Файл {name}.dll збережено, але Rust не підключив мод. Причина в консолі.");
    }

    static void RequireInstalled(ServerInstance server)
    {
        if (server.State is ServerState.NotInstalled or ServerState.Installing)
            throw new PanelException("Спершу дочекайтеся встановлення сервера.");
    }

    /// <summary>Читає метадані, не виконуючи код. null: це не збірка .NET.</summary>
    static (string Version, bool IsMod)? Inspect(byte[] content)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(content));
            if (!pe.HasMetadata) return null;
            var meta = pe.GetMetadataReader();
            if (!meta.IsAssembly) return null;
            var isMod = meta.AssemblyReferences.Any(h =>
                meta.GetString(meta.GetAssemblyReference(h).Name) is "0Harmony" or "Rust.Harmony");
            return (meta.GetAssemblyDefinition().Version.ToString(), isMod);
        }
        catch (BadImageFormatException) { return null; }
    }

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,99}\z")] private static partial Regex NamePattern();
}
