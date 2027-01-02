using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RustServerManager.Panel;

/// <summary>Конструктор карти: налаштування генерації.</summary>
public static class MapBuilderFeature
{
    public static IServiceCollection AddMapBuilder(this IServiceCollection services) => services.AddSingleton<MapTemplates>();

    public static RouteGroupBuilder MapMapBuilder(this RouteGroupBuilder api)
    {
        api.MapGet("/servers/{id}/map-config", (string id, ServerManager servers) => WorldConfigs.Read(servers.Get(id)));
        api.MapPut("/servers/{id}/map-config", (string id, JsonObject config, ServerManager servers) => WorldConfigs.Save(servers.Get(id), config));
        api.MapDelete("/servers/{id}/map-config", (string id, ServerManager servers) => WorldConfigs.Delete(servers.Get(id)));
        api.MapGet("/map-templates", (MapTemplates t) => t.All());
        api.MapPost("/map-templates", (MapTemplate body, MapTemplates t) => t.Save(body.Name, body.Config));
        api.MapDelete("/map-templates/{id}", (string id, MapTemplates t) => t.Delete(id));
        return api;
    }
}

/// <param name="Config">Вміст файлу або null, якщо карта звичайна.</param>
/// <param name="Broken">Файл є, але це не JSON.</param>
/// <param name="MapCreated">Карту для поточного seed і розміру вже створено.</param>
/// <param name="Applied">Її створено саме з цими налаштуваннями.</param>
public record MapConfigView(JsonObject? Config, bool Broken, bool MapCreated, bool Applied);

/// <summary>Файл налаштувань генерації (клас WorldConfig гри) і кількості памʼяток для мода MapRules.</summary>
public static class WorldConfigs
{
    public const string CountsKey = "MonumentCounts";
    const int MaxCount = 100;
    static readonly string[] Tiers = ["PercentageTier0", "PercentageTier1", "PercentageTier2"];
    static readonly string[] Biomes = ["PercentageBiomeArid", "PercentageBiomeTemperate", "PercentageBiomeTundra", "PercentageBiomeArctic"];
    static readonly string[] Switches = ["MainRoads", "SideRoads", "Trails", "Rivers", "Powerlines", "AboveGroundRails", "BelowGroundRails", "UnderwaterLabs"];
    static readonly string[] Lists = ["PrefabBlacklist", "PrefabWhitelist"];
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static MapConfigView Read(ServerInstance server)
    {
        var config = Parse(server.WorldConfigPath);
        var created = MapCreated(server);
        return new(config, config is null && File.Exists(server.WorldConfigPath), created,
            created && JsonNode.DeepEquals(config, Parse(UsedPath(server))));
    }

    public static MapConfigView Save(ServerInstance server, JsonObject config)
    {
        Validate(config);
        var path = server.WorldConfigPath;
        var result = Parse(path);
        if (result is null && File.Exists(path)) File.Copy(path, path + ".bad", true);
        result ??= [];
        // Поля, яких сторінка не знає, лишаються як були.
        foreach (var (key, value) in config) result[key] = value?.DeepClone();
        if (config[CountsKey] is null) result.Remove(CountsKey);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", result.ToJsonString(Json));
        File.Move(path + ".tmp", path, true);
        return Read(server);
    }

    public static MapConfigView Delete(ServerInstance server)
    {
        if (File.Exists(server.WorldConfigPath)) File.Delete(server.WorldConfigPath);
        return Read(server);
    }

    public static void Validate(JsonObject c)
    {
        if (c.ToJsonString().Length > 100_000) throw new PanelException("Налаштувань карти забагато.");
        foreach (var key in Tiers.Concat(Biomes).Append("PercentageBiomeJungle"))
            if (c.ContainsKey(key) && Number(c[key]) is not (>= 0 and <= 1)) throw new PanelException("Частки мають бути від 0 до 100%.");
        if (Number(c["PercentageBiomeArid"]) > .9) throw new PanelException("Пустелі може бути щонайбільше 90%, бо на 100% гра її не створює.");
        // Гра сама зводить суму до 100%, тож людина отримала б не те, що ввела. PercentageBiomeJungle вона з файлу не бере.
        foreach (var group in new[] { Tiers, Biomes })
            if (group.Any(c.ContainsKey) && Math.Abs(group.Sum(k => Number(c[k]) ?? 0) - 1) > 0.005)
                throw new PanelException("Частки біомів і зон мають разом давати 100%.");
        foreach (var key in Switches)
            if (c.ContainsKey(key) && c[key]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) throw Wrong();
        foreach (var key in Lists)
            if (c.ContainsKey(key) && (c[key] is not JsonArray list || list.Any(x => !IsText(x)))) throw Wrong();
        if (c[CountsKey] is not { } counts) return;
        if (counts is not JsonObject rules) throw Wrong();
        foreach (var (key, value) in rules)
        {
            if (key.Length is 0 or > 200) throw Wrong();
            if (Number(value) is not { } n || n is < 0 or > MaxCount || n % 1 != 0) throw new PanelException($"Кількість памʼяток має бути цілим числом від 0 до {MaxCount}.");
        }

        static bool IsText(JsonNode? x) => x?.GetValueKind() == JsonValueKind.String && x.GetValue<string>().Length is > 0 and <= 200;
        static PanelException Wrong() => new("Налаштування карти пошкоджено. Оновіть сторінку і спробуйте ще раз.");
    }

    static double? Number(JsonNode? x) => x?.GetValueKind() == JsonValueKind.Number && double.TryParse(x.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    static JsonObject? Parse(string path)
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null; }
        catch (JsonException) { return null; }
    }

    // ---- Запуск сервера ----

    /// <summary>
    /// Файл налаштувань для запуску або null. Готову карту гра читає з .map і на налаштування не дивиться, але все одно
    /// надсилає їх гравцям, а ті можуть будувати за ними рельєф. Тому з готовою картою діє копія, з якою її створено.
    /// </summary>
    public static string? ForStart(ServerInstance server)
    {
        var used = UsedPath(server);
        try
        {
            if (!MapCreated(server))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(used)!);
                if (File.Exists(server.WorldConfigPath)) File.Copy(server.WorldConfigPath, used, true);
                else File.Delete(used);
                if (Parse(used) is { } config && HasCounts(config)) InstallMapRules(server.Dir);
            }
            return File.Exists(used) ? used : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PanelException($"Не вдалося підготувати налаштування карти: {e.Message}");
        }
    }

    static string UsedPath(ServerInstance s) =>
        Path.Combine(Path.GetDirectoryName(s.WorldConfigPath)!, $"rsmpro-world.{s.Config.Settings.WorldSize}.{s.Config.Settings.Seed}.json");

    /// <summary>Гра називає файл за розміром, seed і версією збережень. Карта іншої версії їй не підходить.</summary>
    static bool MapCreated(ServerInstance s)
    {
        var folder = Path.GetDirectoryName(s.WorldConfigPath)!;
        var name = s.Config.Settings.Level.Replace(" ", "").ToLowerInvariant();
        return Directory.Exists(folder)
            && Directory.EnumerateFiles(folder, $"{name}.{s.Config.Settings.WorldSize}.{s.Config.Settings.Seed}.{SaveVersion(s.Dir) ?? "*"}.map").Any();
    }

    /// <summary>Стала Rust.Protocol.save. null: файлу гри немає або він змінився.</summary>
    static string? SaveVersion(string dir)
    {
        var path = Path.Combine(dir, "RustDedicated_Data", "Managed", "Rust.Global.dll");
        if (!File.Exists(path)) return null;
        try
        {
            using var pe = new PEReader(File.OpenRead(path));
            var meta = pe.GetMetadataReader();
            foreach (var type in meta.TypeDefinitions.Select(meta.GetTypeDefinition).Where(t => meta.GetString(t.Name) == "Protocol" && meta.GetString(t.Namespace) == "Rust"))
                foreach (var field in type.GetFields().Select(meta.GetFieldDefinition))
                    if (meta.GetString(field.Name) == "save" && !field.GetDefaultValue().IsNil)
                        return meta.GetBlobReader(meta.GetConstant(field.GetDefaultValue()).Value).ReadInt32().ToString();
        }
        catch (Exception e) when (e is BadImageFormatException or IOException) { }
        return null;
    }

    // ---- Мод MapRules ----

    public static bool HasCounts(JsonObject config) => config[CountsKey] is JsonObject { Count: > 0 };

    /// <summary>Кладе мод, без якого гра не знає про кількості. Він лежить усередині панелі, тож інтернет не потрібен.</summary>
    public static void InstallMapRules(string dir)
    {
        using var source = typeof(WorldConfigs).Assembly.GetManifestResourceStream("MapRules.dll")!;
        var content = new byte[source.Length];
        source.ReadExactly(content);
        var path = Path.Combine(dir, "HarmonyMods", "MapRules.dll");
        var off = Path.Combine(dir, "HarmonyMods-disabled", "MapRules.dll");
        if (File.Exists(off)) File.Delete(off);
        // Новішу версію, встановлену з GitHub, не чіпаємо.
        if (File.Exists(path) && Version.TryParse(HarmonyMods.VersionOf(File.ReadAllBytes(path)), out var now)
            && now > Version.Parse(HarmonyMods.VersionOf(content))) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }
}

public record MapTemplate(string? Id, string Name, JsonObject Config);

/// <summary>Збережені шаблони карти, спільні для всіх серверів.</summary>
public sealed class MapTemplates(ConfigStore store)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    readonly Lock _lock = new();
    string FilePath => Path.Combine(store.Root, "map-templates.json");

    public List<MapTemplate> All()
    {
        lock (_lock) return File.Exists(FilePath) ? JsonSerializer.Deserialize<List<MapTemplate>>(File.ReadAllText(FilePath)) ?? [] : [];
    }

    /// <summary>Шаблон із такою самою назвою замінюється.</summary>
    public List<MapTemplate> Save(string? name, JsonObject? config)
    {
        name = name?.Trim() ?? "";
        if (name.Length is 0 or > 60) throw new PanelException("Назва шаблону має містити від 1 до 60 символів.");
        if (config is null) throw new PanelException("Перевірте, чи всі поля заповнено правильно.");
        WorldConfigs.Validate(config);
        lock (_lock)
        {
            var all = All();
            all.RemoveAll(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (all.Count >= 100) throw new PanelException("Шаблонів уже 100. Видаліть непотрібні.");
            all.Add(new(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4)), name, config));
            return Write(all);
        }
    }

    public List<MapTemplate> Delete(string id)
    {
        lock (_lock) return Write(All().Where(t => t.Id != id).ToList());
    }

    List<MapTemplate> Write(List<MapTemplate> all)
    {
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(all, Json));
        File.Move(FilePath + ".tmp", FilePath, true);
        return all;
    }
}
