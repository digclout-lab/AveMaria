using RustServerManager.Panel;

public class TrayTests
{
    [Fact]
    public void Меню_мовою_Windows_або_англійською()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/RustServerManager.Panel/wwwroot"));
        Assert.Null(Tray.Texts(root, "uk"));
        Assert.Equal("Panel öffnen", Tray.Texts(root, "de")!["Відкрити панель"]);
        Assert.Equal("Open the panel", Tray.Texts(root, "ja")!["Відкрити панель"]);
    }
}
