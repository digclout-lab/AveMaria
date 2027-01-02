using RustServerManager.Panel;

public partial class ServerTests
{
    string ConfigFile(string name, string text)
    {
        var path = Path.Combine(_server.Dir, "HarmonyConfig", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task Harmony_config_lists_files_and_saves()
    {
        Assert.Throws<PanelException>(() => HarmonyConfigs.Read(_server.Dir, "Mod", null));
        ConfigFile("Mod/a.json", "[]");
        ConfigFile("Mod/data/x.json", "{}");
        ConfigFile("Mod.json", "{}");
        var path = ConfigFile("Mod/config.json", "{ \"A\": 1.0 }");
        var c = HarmonyConfigs.Read(_server.Dir, "Mod", null);
        Assert.Equal(["config.json", "a.json", "data/x.json", "Mod.json"], c.Files);
        Assert.Equal(("config.json", "{ \"A\": 1.0 }"), (c.File, c.Text));

        Assert.False(await HarmonyConfigs.SaveAsync(_server, "Mod", "config.json", "{ \"A\": 2.0 }"));
        Assert.Equal("{ \"A\": 2.0 }", File.ReadAllText(path));
        await Assert.ThrowsAsync<PanelException>(() => HarmonyConfigs.SaveAsync(_server, "Mod", "config.json", "{ \"A\": "));
        Assert.Equal("{ \"A\": 2.0 }", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("../Other/config.json")] [InlineData("..\\Other\\config.json")] [InlineData("new.json")] [InlineData("")]
    public async Task Harmony_config_rejects_other_files(string file)
    {
        ConfigFile("Mod/config.json", "{}");
        ConfigFile("Other/config.json", "{}");
        Assert.Throws<PanelException>(() => HarmonyConfigs.Read(_server.Dir, "Mod", file));
        await Assert.ThrowsAsync<PanelException>(() => HarmonyConfigs.SaveAsync(_server, "Mod", file, "[]"));
    }

    [Fact]
    public async Task Harmony_config_is_written_between_unload_and_load()
    {
        await HarmonyMods.SaveAsync(_server, "Mod.dll", Dll("0Harmony"));
        ConfigFile("Mod/config.json", "{}");
        await Run();
        Assert.True(await HarmonyConfigs.SaveAsync(_server, "Mod", "config.json", "{ \"A\": 1 }"));
        Assert.Equal(["harmony.unload Mod", "harmony.load Mod"], Commands());
        await HarmonyMods.SetEnabledAsync(_server, "Mod", false);
        Assert.False(await HarmonyConfigs.SaveAsync(_server, "Mod", "config.json", "{ \"A\": 2 }"));
    }
}
