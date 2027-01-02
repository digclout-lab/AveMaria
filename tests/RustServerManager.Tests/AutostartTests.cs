using RustServerManager.Panel;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

/// <summary>Записи лише у власному тимчасовому ключі, справжній автозапуск не змінюється.</summary>
public sealed class WindowsAutostartTests : IDisposable
{
    readonly string _key = $@"Software\RustServerManagerTest-{Guid.NewGuid():n}";
    const string Exe = @"C:\Мої програми\Rust Server Manager PRO\RustServerManagerPRO.exe";

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, false);
        Registry.CurrentUser.DeleteSubKeyTree(_key + "Approved", false);
    }

    [Fact]
    public void Writes_quoted_path_and_removes_it()
    {
        var a = new WindowsAutostart(Exe, true, _key);
        Assert.False(a.Status().Enabled);
        Assert.True(a.Set(true).Enabled);
        using (var key = Registry.CurrentUser.OpenSubKey(_key)) Assert.Equal($"\"{Exe}\" --OpenBrowser false", key!.GetValue("Rust Server Manager PRO"));
        Assert.False(a.Set(false).Enabled);
        Assert.False(a.Set(false).Enabled); // удруге теж без помилки
    }

    [Fact]
    public void Shows_moved_folder_and_task_manager_block()
    {
        new WindowsAutostart(@"D:\Стара\RustServerManagerPRO.exe", true, _key).Set(true);
        var a = new WindowsAutostart(Exe, true, _key);
        Assert.Equal(new(true, false, @"D:\Стара\RustServerManagerPRO.exe", true, false), a.Status());
        Assert.Equal(new(true, true, null, false, false), a.Set(true));
        using (var key = Registry.CurrentUser.CreateSubKey(_key + "Approved")) key.SetValue("Rust Server Manager PRO", new byte[] { 3, 0, 0, 0 });
        Assert.True(a.Status().Blocked);
    }

    [Fact]
    public void Development_build_cannot_be_registered() => Assert.Throws<PanelException>(() => new WindowsAutostart(Exe, false, _key).Set(true));
}

public sealed partial class ServerTests
{
    sealed class Lifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => default;
        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        public void StopApplication() { }
    }

    static readonly Logon Morning = new(new(2027, 1, 1, 6, 0, 0, DateTimeKind.Utc), TimeSpan.Zero);
    static readonly Logon Evening = new(new(2027, 1, 1, 18, 0, 0, DateTimeKind.Utc), TimeSpan.Zero);

    ServerManager Manager() => new(_store, new FakeSteam(_store), _oxide);
    ServerAutostart Autostart(ServerManager m) => new(_store, m, new Lifetime(), NullLogger<ServerAutostart>.Instance) { Limit = TimeSpan.FromSeconds(30) };

    [Fact]
    public void Logon_time_is_known_and_stable()
    {
        var logon = Logon.Current();
        Assert.InRange(logon.At, DateTime.UtcNow.AddYears(-1), DateTime.UtcNow);
        Assert.True(logon.Same(Logon.Current().At));
    }

    [Fact]
    public async Task Autostart_continues_after_failure_and_runs_once_per_logon()
    {
        _server.Update(c => c with { AutoStart = true });
        // Перший у черзі не запуститься: такої карти немає.
        Directory.CreateDirectory(_store.ServerDir("bad"));
        File.WriteAllText(Path.Combine(_store.ServerDir("bad"), "RustDedicated.exe"), "");
        _store.Save(_server.Config with { Id = "bad", Settings = _server.Config.Settings with { Name = "!", Level = "Немає" } });
        using var manager = Manager();
        var (good, bad) = (manager.Get("test"), manager.Get("bad"));
        var failed = new List<string>();
        manager.Event += (s, kind, _) => { if (kind == "failed") failed.Add(s.Config.Id); };

        await Autostart(manager).RunAsync(Morning, default);
        _pids.Add(good.Config.Pid!.Value);
        Assert.Equal(ServerState.Running, good.State);
        Assert.Equal(["bad"], failed);
        Assert.Contains(bad.Log.Snapshot(), l => l.Kind == "error" && l.Text.StartsWith("Запуск разом із панеллю: "));

        await good.StopAsync(); // людина зупинила сервер, а панель оновилася
        await Autostart(manager).RunAsync(Morning, default);
        Assert.Equal(ServerState.Stopped, good.State);

        await Autostart(manager).RunAsync(Evening, default); // новий вхід у Windows
        _pids.Add(good.Config.Pid!.Value);
        Assert.Equal(ServerState.Running, good.State);
        await good.StopAsync();
    }

    [Fact]
    public async Task Autostart_resumes_queue_but_respects_the_person()
    {
        _server.Update(c => c with { AutoStart = true });
        var path = Path.Combine(_store.Root, "autostart.json");
        using var manager = Manager();
        var server = manager.Get("test");

        // Панель закрили, доки сервер чекав у черзі, а людина тим часом вимкнула перемикач.
        File.WriteAllText(path, $$"""{"Logon":"{{Morning.At:O}}","Pending":["зник","test"]}""");
        server.Update(c => c with { AutoStart = false });
        await Autostart(manager).RunAsync(Morning, default);
        Assert.Equal(ServerState.Stopped, server.State);

        server.Update(c => c with { AutoStart = true });
        await Autostart(manager).RunAsync(Morning, default); // черга вже порожня
        Assert.Equal(ServerState.Stopped, server.State);

        File.WriteAllText(path, $$"""{"Logon":"{{Morning.At:O}}","Pending":["зник","test"]}""");
        await Autostart(manager).RunAsync(Morning, default);
        _pids.Add(server.Config.Pid!.Value);
        Assert.Equal(ServerState.Running, server.State);
        await server.StopAsync();
    }
}
