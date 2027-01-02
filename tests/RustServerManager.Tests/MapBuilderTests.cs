using System.Text.Json.Nodes;
using RustServerManager.Panel;

public sealed class MapBuilderTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly ConfigStore _store;
    readonly ServerInstance _server;

    public MapBuilderTests()
    {
        _store = new ConfigStore(_root);
        var config = new ServerConfig { Id = "a", RconPassword = "x", Settings = new() { Name = "A", Cores = [0], Seed = 777, WorldSize = 3000 } };
        _store.Save(config);
        _server = new(config, _store, new FakeSteam(_store), new FakeOxide(_store));
        Directory.CreateDirectory(Folder);
    }

    public void Dispose() { _server.Dispose(); Directory.Delete(_root, true); }

    string Folder => Path.GetDirectoryName(_server.WorldConfigPath)!;
    static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void Saving_keeps_unknown_fields_and_removes_counts()
    {
        File.WriteAllText(_server.WorldConfigPath, """{"Future":{"a":1},"Rivers":true,"MonumentCounts":{"x/":2}}""");
        var view = WorldConfigs.Save(_server, Obj("""{"Rivers":false,"PrefabBlacklist":["monument/swamp/"]}"""));
        Assert.True(JsonNode.DeepEquals(Obj("""{"Future":{"a":1},"Rivers":false,"PrefabBlacklist":["monument/swamp/"]}"""), view.Config));
        Assert.Null(WorldConfigs.Delete(_server).Config);
        Assert.False(File.Exists(_server.WorldConfigPath));
    }

    [Fact]
    public void Broken_file_is_reported_and_kept_as_copy()
    {
        File.WriteAllText(_server.WorldConfigPath, "{ oops");
        Assert.True(WorldConfigs.Read(_server).Broken);
        Assert.False(WorldConfigs.Save(_server, Obj("""{"Trails":false}""")).Broken);
        Assert.Equal("{ oops", File.ReadAllText(_server.WorldConfigPath + ".bad"));
    }

    [Theory]
    [InlineData("""{"PercentageTier0":0.5,"PercentageTier1":0.5,"PercentageTier2":0.5}""")]
    [InlineData("""{"PercentageBiomeTemperate":1}""", true)]
    [InlineData("""{"PercentageBiomeArid":1}""")]
    [InlineData("""{"PercentageBiomeArid":0.5}""")]
    [InlineData("""{"PercentageBiomeJungle":1.5}""")]
    [InlineData("""{"PercentageBiomeJungle":"1"}""")]
    [InlineData("""{"Rivers":"no"}""")]
    [InlineData("""{"Rivers":null}""")]
    [InlineData("""{"PrefabBlacklist":[""]}""")] // порожній рядок є в кожному шляху: зникло б усе
    [InlineData("""{"PrefabWhitelist":"harbor"}""")]
    [InlineData("""{"MonumentCounts":{"":1}}""")]
    [InlineData("""{"MonumentCounts":{"a":1.5}}""")]
    [InlineData("""{"MonumentCounts":{"a":101}}""")]
    [InlineData("""{"MonumentCounts":{"a":null}}""")]
    [InlineData("""{"MonumentCounts":[1]}""")]
    [InlineData("""{"PercentageBiomeArid":0.333,"PercentageBiomeTemperate":0.333,"PercentageBiomeTundra":0.334,"MonumentCounts":{"a":3}}""", true)]
    public void Values_are_checked(string json, bool good = false)
    {
        if (good) WorldConfigs.Validate(Obj(json));
        else Assert.Throws<PanelException>(() => WorldConfigs.Validate(Obj(json)));
    }

    [Fact]
    public void Created_map_keeps_its_settings_until_new_world()
    {
        Assert.Null(WorldConfigs.ForStart(_server));
        WorldConfigs.Save(_server, Obj("""{"Rivers":false}"""));
        var used = WorldConfigs.ForStart(_server)!;
        Assert.Equal(Folder, Path.GetDirectoryName(used));
        File.WriteAllText(Path.Combine(Folder, "proceduralmap.3000.777.291.map"), "");
        Assert.True(WorldConfigs.Read(_server) is { MapCreated: true, Applied: true });

        WorldConfigs.Save(_server, Obj("""{"Rivers":true}"""));
        Assert.True(WorldConfigs.Read(_server) is { MapCreated: true, Applied: false });
        Assert.Contains("false", File.ReadAllText(WorldConfigs.ForStart(_server)!)); // карта ще стара

        _server.Update(c => c with { Settings = c.Settings with { Seed = 778 } });
        Assert.False(WorldConfigs.Read(_server).MapCreated);
        Assert.Contains("true", File.ReadAllText(WorldConfigs.ForStart(_server)!));

        WorldConfigs.Delete(_server);
        Assert.Null(WorldConfigs.ForStart(_server)); // нова звичайна карта
        _server.Update(c => c with { Settings = c.Settings with { Seed = 777 } });
        Assert.NotNull(WorldConfigs.ForStart(_server)); // стара карта пам'ятає свої налаштування
    }

    [Fact]
    public void Counts_install_the_mod()
    {
        var mod = Path.Combine(_server.Dir, "HarmonyMods", "MapRules.dll");
        WorldConfigs.Save(_server, Obj("""{"Rivers":false}"""));
        WorldConfigs.ForStart(_server);
        Assert.False(File.Exists(mod));
        WorldConfigs.Save(_server, Obj("""{"MonumentCounts":{"monument/harbor/harbor_":4}}"""));
        WorldConfigs.ForStart(_server);
        Assert.True(HarmonyMods.List(_server.Dir).Single() is { Name: "MapRules", Enabled: true, IsMod: true });
        WorldConfigs.ForStart(_server); // той самий файл удруге не заважає
    }

    [Fact]
    public void Templates_are_replaced_by_name_and_deleted()
    {
        var t = new MapTemplates(_store);
        t.Save("Моя", Obj("""{"Rivers":false}"""));
        var saved = Assert.Single(t.Save(" моя ", Obj("""{"Rivers":true}""")));
        Assert.Equal("моя", saved.Name);
        Assert.Throws<PanelException>(() => t.Save(" ", []));
        Assert.Throws<PanelException>(() => t.Save("x", Obj("""{"Rivers":1}""")));
        Assert.Single(new MapTemplates(_store).All());
        Assert.Empty(t.Delete(saved.Id!));
    }
}
