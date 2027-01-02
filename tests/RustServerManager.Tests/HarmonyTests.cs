using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using RustServerManager.Panel;

public partial class ServerTests
{
    /// <summary>Найменша збірка .NET, яка посилається на вказану бібліотеку.</summary>
    static byte[] Dll(string reference, int major = 1)
    {
        var m = new MetadataBuilder();
        m.AddModule(0, m.GetOrAddString("Mod.dll"), m.GetOrAddGuid(Guid.NewGuid()), default, default);
        m.AddAssembly(m.GetOrAddString("Mod"), new Version(major, 2, 3, 0), default, default, default, AssemblyHashAlgorithm.None);
        m.AddAssemblyReference(m.GetOrAddString(reference), new Version(2, 0, 0, 0), default, default, default, default);
        m.AddTypeDefinition(default, default, m.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        var blob = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(m), new BlobBuilder()).Serialize(blob);
        return blob.ToArray();
    }

    string[] Commands() => _server.Log.Snapshot().Where(l => l.Kind == "cmd").Select(l => l.Text).ToArray();

    [Fact]
    public async Task Harmony_mod_on_stopped_server()
    {
        Assert.False(await HarmonyMods.SaveAsync(_server, "Cool.Mod.dll", Dll("0Harmony")));
        Assert.Equal(new HarmonyMod("Cool.Mod", "1.2.3.0", true, true), Assert.Single(HarmonyMods.List(_server.Dir)));
        Assert.True(File.Exists(Path.Combine(_server.Dir, "HarmonyMods", "Cool.Mod.dll")));
        await HarmonyMods.SetEnabledAsync(_server, "Cool.Mod", false);
        await HarmonyMods.SaveAsync(_server, "Cool.Mod.dll", Dll("0Harmony")); // оновлення не вмикає вимкнений мод
        Assert.False(Assert.Single(HarmonyMods.List(_server.Dir)).Enabled);
        await HarmonyMods.DeleteAsync(_server, "Cool.Mod");
        Assert.Empty(HarmonyMods.List(_server.Dir));
        Assert.Empty(Commands());
    }

    [Fact]
    public async Task Harmony_mod_is_applied_to_running_server()
    {
        await Run();
        Assert.True(await HarmonyMods.SaveAsync(_server, "Mod.dll", Dll("0Harmony")));
        Assert.True(await HarmonyMods.SaveAsync(_server, "Mod.dll", Dll("0Harmony")));
        await HarmonyMods.SetEnabledAsync(_server, "Mod", false);
        await HarmonyMods.SetEnabledAsync(_server, "Mod", true);
        await HarmonyMods.DeleteAsync(_server, "Mod");
        Assert.False(await HarmonyMods.SaveAsync(_server, "Lib.dll", Dll("mscorlib"))); // бібліотеку не підключаємо як мод
        Assert.False(Assert.Single(HarmonyMods.List(_server.Dir)).IsMod);
        Assert.Equal(["harmony.load Mod", "harmony.load Mod", "harmony.unload Mod", "harmony.load Mod", "harmony.unload Mod"], Commands());
    }

    [Fact]
    public async Task Harmony_mod_is_reloaded_only_when_active()
    {
        await HarmonyMods.SaveAsync(_server, "Mod.dll", Dll("0Harmony"));
        await Assert.ThrowsAsync<PanelException>(() => HarmonyMods.ReloadAsync(_server, "Mod"));
        await Run();
        await HarmonyMods.ReloadAsync(_server, "Mod");
        Assert.Equal(["harmony.load Mod"], Commands());
        await HarmonyMods.SetEnabledAsync(_server, "Mod", false);
        await Assert.ThrowsAsync<PanelException>(() => HarmonyMods.ReloadAsync(_server, "Mod"));
    }

    [Fact]
    public async Task Harmony_reports_mod_that_rust_rejected()
    {
        await Run();
        var e = await Assert.ThrowsAsync<PanelException>(() => HarmonyMods.SaveAsync(_server, "Broken.dll", Dll("0Harmony")));
        Assert.Contains("не підключив", e.Message);
        Assert.Single(HarmonyMods.List(_server.Dir)); // файл лишається, його можна вимкнути або замінити
    }

    [Theory]
    [InlineData("..\\evil.dll")] [InlineData("../evil.dll")] [InlineData("a b.dll")] [InlineData(".dll")] [InlineData("..dll")] [InlineData("mod.cs")]
    public async Task Harmony_rejects_unsafe_names(string name) =>
        await Assert.ThrowsAsync<PanelException>(() => HarmonyMods.SaveAsync(_server, name, Dll("0Harmony")));

    [Fact]
    public async Task Harmony_rejects_files_that_are_not_dotnet()
    {
        await Assert.ThrowsAsync<PanelException>(() => HarmonyMods.SaveAsync(_server, "a.dll", [1, 2, 3]));
        var native = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "version.dll"));
        await Assert.ThrowsAsync<PanelException>(() => HarmonyMods.SaveAsync(_server, "a.dll", native));
    }
}
