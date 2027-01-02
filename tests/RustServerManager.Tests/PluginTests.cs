using System.Text;
using RustServerManager.Panel;

public sealed class PluginTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("ave").FullName;
    readonly PluginService _plugins = new(new HttpClient());
    static readonly byte[] Source = Encoding.UTF8.GetBytes("""[Info("Kits Pro", "Me", "1.2.3")] class Kits {}""");
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Save_disable_update_enable_delete()
    {
        _plugins.Save(_dir, "Kits.cs", Source);
        Assert.Equal(new PluginInfo("Kits", "Kits Pro", "Me", "1.2.3", true), Assert.Single(_plugins.List(_dir)));
        _plugins.SetEnabled(_dir, "Kits", false);
        _plugins.Save(_dir, "Kits.cs", Source); // оновлення не вмикає вимкнений плагін
        Assert.False(Assert.Single(_plugins.List(_dir)).Enabled);
        _plugins.SetEnabled(_dir, "Kits", true);
        Assert.True(Assert.Single(_plugins.List(_dir)).Enabled);
        _plugins.Delete(_dir, "Kits");
        Assert.Empty(_plugins.List(_dir));
    }

    [Theory]
    [InlineData("..\\evil.cs")] [InlineData("../evil.cs")] [InlineData("a:b.cs")] [InlineData("evil.dll")] [InlineData(".cs")]
    public void Rejects_unsafe_names(string name) => Assert.Throws<PanelException>(() => _plugins.Save(_dir, name, Source));

    [Fact] public void Rejects_unsafe_config_name() => Assert.Throws<PanelException>(() => _plugins.WriteConfig(_dir, "..\\x", "{}"));

    [Fact]
    public void Config_must_be_json()
    {
        Assert.Throws<PanelException>(() => _plugins.WriteConfig(_dir, "Kits", "{ oops"));
        _plugins.WriteConfig(_dir, "Kits", "{\"a\": 1}");
        Assert.Equal("{\"a\": 1}", _plugins.ReadConfig(_dir, "Kits"));
    }
}
