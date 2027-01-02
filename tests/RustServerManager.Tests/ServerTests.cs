using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using RustServerManager.Panel;

class FakeSteam(ConfigStore s) : SteamCmd(s, new HttpClient())
{
    public override Task InstallAsync(string dir, ConsoleLog log, Action<string> activity, CancellationToken ct) => Task.CompletedTask;
}

class FakeOxide(ConfigStore s) : OxideService(s, new HttpClient())
{
    public int Installs;
    public override Task<string> InstallAsync(string dir, CancellationToken ct) { Installs++; return Task.FromResult("2.0"); }
}

public sealed partial class ServerTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly ConfigStore _store;
    readonly FakeOxide _oxide;
    readonly List<int> _pids = [];
    ServerInstance _server;

    public ServerTests()
    {
        _store = new ConfigStore(_root);
        _oxide = new FakeOxide(_store);
        var ports = Enumerable.Range(0, 4).Select(_ => new TcpListener(IPAddress.Loopback, 0)).ToList();
        ports.ForEach(p => p.Start());
        var n = ports.Select(p => ((IPEndPoint)p.LocalEndpoint).Port).ToArray();
        ports.ForEach(p => p.Stop());
        var config = new ServerConfig
        {
            Id = "test", RconPassword = "secret", Installed = true,
            Settings = new() { Name = "Тест із пробілом", GamePort = n[0], QueryPort = n[1], RconPort = n[2], AppPort = n[3], Cores = [0, 2], MemoryMb = 600, AutoRestart = false }
        };
        var fake = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "FakeRust", "bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net11.0"));
        Directory.CreateDirectory(_store.ServerDir("test"));
        foreach (var f in Directory.GetFiles(fake)) File.Copy(f, Path.Combine(_store.ServerDir("test"), Path.GetFileName(f)));
        _store.Save(config);
        _server = Open(config);
    }

    ServerInstance Open(ServerConfig c) => new(c, _store, new FakeSteam(_store), _oxide) { RestartDelay = TimeSpan.FromMilliseconds(200) };
    bool Logged(string text) => _server.Log.Snapshot().Any(l => l.Text.Contains(text));

    static async Task Until(Func<bool> done, int seconds = 30)
    {
        for (var i = 0; i < seconds * 20 && !done(); i++) await Task.Delay(50);
        Assert.True(done(), "Не дочекалися");
    }

    async Task Run()
    {
        _server.Start();
        _pids.Add(_server.Config.Pid!.Value);
        await Until(() => _server.State == ServerState.Running);
    }

    public void Dispose()
    {
        _server.Dispose();
        foreach (var pid in _pids.Append(_server.Config.Pid ?? 0).Where(p => p > 0))
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.ProcessName == "RustDedicated") { p.Kill(); p.WaitForExit(); }
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        for (var i = 0; ; i++)
            try { Directory.Delete(_root, true); break; }
            catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }

    [Fact]
    public async Task Start_command_and_graceful_stop()
    {
        await Run();
        Assert.Equal(3, _server.Players);
        await Until(() => Logged("Loading Тест із пробілом"));
        await _server.CommandAsync("status");
        Assert.True(Logged("players : 3") && Logged("привіт"));
        await _server.CommandAsync("affinity");
        Assert.Contains(_server.Log.Snapshot(), l => l is { Kind: "reply", Text: "5" }); // ядра 0 і 2
        Assert.Throws<PanelException>(_server.Install);
        await _server.StopAsync();
        Assert.Equal(ServerState.Stopped, _server.State);
        Assert.True(Logged("World saved") && Logged("Сервер зупинено"));
        Assert.Null(_server.Config.Pid);
    }

    [Fact]
    public async Task Memory_limit_is_enforced_and_explained()
    {
        await Run();
        _ = _server.CommandAsync("eat");
        await Until(() => _server.State == ServerState.Stopped, 60);
        Assert.True(Logged("несподівано завершився"));
        Assert.True(Logged("серверу забракло виділеної памʼяті"));
    }

    [Fact]
    public async Task Crash_restarts_but_quit_does_not()
    {
        _server.Update(c => c with { Settings = c.Settings with { AutoRestart = true } });
        await Run();
        var pid = _server.Config.Pid;
        await _server.CommandAsync("crash");
        await Until(() => _server.State == ServerState.Running && _server.Config.Pid is { } next && next != pid);
        await _server.CommandAsync("quit");
        await Until(() => _server.State == ServerState.Stopped);
        await Task.Delay(1000);
        Assert.Equal(ServerState.Stopped, _server.State);
    }

    [Fact]
    public async Task Panel_restart_keeps_server_and_reattaches()
    {
        await Run();
        var pid = _server.Config.Pid;
        _server.Dispose();
        await Task.Delay(500);
        Assert.False(Process.GetProcessById(pid!.Value).HasExited);
        _server = Open(_store.LoadAll().Single());
        await Until(() => _server.State == ServerState.Running);
        Assert.Equal(pid, _server.Config.Pid);
        await _server.StopAsync();
        Assert.Equal(ServerState.Stopped, _server.State);
    }

    [Fact]
    public async Task Busy_port_is_reported()
    {
        var busy = new TcpListener(IPAddress.Loopback, _server.Config.Settings.RconPort);
        busy.Start();
        Assert.Contains("зайнятий", Assert.Throws<PanelException>(_server.Start).Message);
        busy.Stop();
        await Run();
    }

    [Fact]
    public void Map_removed_from_the_game_is_reported()
    {
        _server.Update(c => c with { Settings = c.Settings with { Level = "Barren" } });
        Assert.Contains("Barren", Assert.Throws<PanelException>(_server.Start).Message);
        Assert.Equal(ServerState.Stopped, _server.State);
    }

    [Fact]
    public async Task Rust_update_reinstalls_oxide()
    {
        _server.InstallOxide();
        await Until(() => _server.State == ServerState.Stopped);
        _server.Install();
        await Until(() => _server.State == ServerState.Stopped);
        Assert.Equal(2, _oxide.Installs);
        Assert.Equal("2.0", _server.Config.OxideVersion);
    }
}
