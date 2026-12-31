using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using AveMaria.Panel;

public sealed class AutoUpdateTests : IDisposable
{
    sealed class Steam(ConfigStore s) : SteamCmd(s, new HttpClient())
    {
        public RustBuild Latest = new(2, DateTime.UtcNow.AddDays(-2));
        public bool Offline;
        public Action<string>? OnInstall;
        public int Installs;
        public override Task<RustBuild> LatestAsync(TimeSpan wait, CancellationToken ct) => Offline ? throw new PanelException("Steam не відповів") : Task.FromResult(Latest);
        public override Task InstallAsync(string dir, ConsoleLog log, Action<string> activity, CancellationToken ct)
        {
            Installs++;
            if (OnInstall is { } custom) custom(dir); else Manifest(dir, Latest.Id);
            return Task.CompletedTask;
        }
    }

    sealed class Oxide(ConfigStore s) : OxideService(s, new HttpClient())
    {
        public string Version = "2.0";
        public DateTime Published = DateTime.UtcNow.AddDays(-1);
        public bool Offline, InstallFails;
        public int Installs;
        public override Task<(string Version, string Url, string Sha256, DateTime Published)> LatestAsync(CancellationToken ct) =>
            Offline ? throw new HttpRequestException("немає звʼязку") : Task.FromResult((Version, "", "", Published));
        public override Task<string> InstallAsync(string dir, CancellationToken ct) { Installs++; return InstallFails ? throw new HttpRequestException("немає звʼязку") : Task.FromResult(Version); }
    }

    sealed class Backups : BackupService
    {
        public bool Fails;
        public readonly List<(string Reason, ServerState State)> Made = [];
        public override Task<BackupInfo> CreateAsync(ServerInstance server, string reason, CancellationToken ct)
        {
            if (Fails) throw new PanelException("диск заповнено");
            Made.Add((reason, server.State));
            return Task.FromResult(new BackupInfo("a.zip", DateTime.Now, 1, reason));
        }
    }

    static void Manifest(string dir, long build, int flags = 4)
    {
        Directory.CreateDirectory(Path.Combine(dir, "steamapps"));
        File.WriteAllText(Path.Combine(dir, "steamapps", "appmanifest_258550.acf"),
            $"\"AppState\"\n{{\n\t\"appid\"\t\t\"258550\"\n\t\"StateFlags\"\t\t\"{flags}\"\n\t\"SizeOnDisk\"\t\t\"5574927424\"\n\t\"buildid\"\t\t\"{build}\"\n\t\"TargetBuildID\"\t\t\"99\"\n}}");
    }

    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly Steam _steam;
    readonly Oxide _oxide;
    readonly Backups _backups = new();
    readonly ServerInstance _server;
    readonly List<string> _events = [];
    readonly List<int> _pids = [];
    AutoUpdateService _updates;
    static readonly UpdateOptions Now = new(Minutes: 0);

    public AutoUpdateTests()
    {
        var store = new ConfigStore(_root);
        (_steam, _oxide) = (new(store), new(store));
        var ports = Enumerable.Range(0, 4).Select(_ => new TcpListener(IPAddress.Loopback, 0)).ToList();
        ports.ForEach(p => p.Start());
        var n = ports.Select(p => ((IPEndPoint)p.LocalEndpoint).Port).ToArray();
        ports.ForEach(p => p.Stop());
        var dir = store.ServerDir("test");
        var fake = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "FakeRust", "bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net11.0"));
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(fake)) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
        Manifest(dir, 1);
        _server = new(new ServerConfig
        {
            Id = "test", RconPassword = "secret", Installed = true, OxideVersion = "1.0",
            Settings = new() { Name = "Т", GamePort = n[0], QueryPort = n[1], RconPort = n[2], AppPort = n[3], Cores = [0], MemoryMb = 600, AutoRestart = false }
        }, store, _steam, _oxide);
        _server.Event += (_, kind, text) => _events.Add($"{kind}: {text}");
        _updates = Service();
    }

    AutoUpdateService Service(long freeGb = 100, int minuteMs = 60000) =>
        new(_steam, _oxide, _backups) { FreeBytes = _ => freeGb << 30, Minute = TimeSpan.FromMilliseconds(minuteMs) };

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
        _events.Clear();
    }

    bool Logged(string text) => _server.Log.Snapshot().Any(l => l.Text.Contains(text));
    Task Scheduled(UpdateOptions? o = null) => _updates.RunScheduledAsync(_server, o ?? Now, default);

    public void Dispose()
    {
        _server.Dispose();
        foreach (var pid in _pids.Append(_server.Config.Pid ?? 0).Where(p => p > 0))
            try { using var p = Process.GetProcessById(pid); if (p.ProcessName == "RustDedicated") { p.Kill(); p.WaitForExit(); } }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        for (var i = 0; ; i++)
            try { Directory.Delete(_root, true); break; }
            catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }

    [Fact]
    public void Reads_public_branch_and_manifest()
    {
        const string depots = "\"depots\"\n{\n\"258551\"\n{\n\"manifests\"\n{\n\"public\"\n{\n\"gid\"\t\"5\"\n}\n}\n}\n";
        var build = SteamCmd.ParseLatest(depots + "\"branches\"\n{\n\t\"staging\"\n\t{\n\t\t\"buildid\"\t\t\"9\"\n\t\t\"timeupdated\"\t\t\"1\"\n\t}\n\t\"public\"\n\t{\n\t\t\"buildid\"\t\t\"27502668\"\n\t\t\"timeupdated\"\t\t\"1797599682\"\n\t\t\"timebuildupdated\"\t\t\"1797593288\"\n\t}\n}\n}");
        Assert.Equal(new RustBuild(27502668, new DateTime(2026, 12, 18, 13, 14, 42)), build);
        Assert.Null(SteamCmd.ParseLatest("[  0%] Checking for available updates..."));
        Assert.Null(SteamCmd.ParseLatest(depots));
        Assert.Equal(1, SteamCmd.InstalledBuild(_server.Dir));
        Assert.Null(SteamCmd.InstalledBuild(_root));
        Assert.False(SteamCmd.IsPartial(_root));
    }

    [Fact]
    public void Options_have_defaults_and_limits()
    {
        Assert.Equal(new UpdateOptions(true, 15, true, 24, null), UpdateOptions.Read(null));
        Assert.Equal(new UpdateOptions(false, 5, true, 24, "x"), UpdateOptions.Read(new JsonObject { ["backup"] = false, ["minutes"] = 5, ["message"] = "x" }));
        Assert.Throws<PanelException>(() => UpdateOptions.Read(new JsonObject { ["minutes"] = 9999 }));
        Assert.Throws<PanelException>(() => UpdateOptions.Read(new JsonObject { ["minutes"] = "скоро" }));
    }

    [Fact]
    public async Task Without_new_version_players_are_not_disturbed()
    {
        _steam.Latest = new(1, DateTime.UtcNow.AddDays(-9));
        _oxide.Version = "1.0";
        await Run();
        var pid = _server.Config.Pid;
        await Scheduled(new(Minutes: 15));
        Assert.Equal(pid, _server.Config.Pid);
        Assert.False(Logged("Повідомлення гравцям"));
        Assert.Empty(_events);
        Assert.Empty(_backups.Made);
        await Assert.ThrowsAsync<PanelException>(() => _updates.StartAsync(_server, Now, default));
    }

    [Fact]
    public async Task Updates_running_server_with_countdown_and_starts_it_again()
    {
        _updates = Service(minuteMs: 100);
        await Run();
        var pid = _server.Config.Pid;
        await _updates.StartAsync(_server, new(Minutes: 15, Message: "ще {0} хв"), default);
        await Assert.ThrowsAsync<PanelException>(() => _updates.StartAsync(_server, Now, default)); // друге одночасно не почнеться
        await _updates.Background;
        _pids.Add(_server.Config.Pid!.Value);
        Assert.Equal(ServerState.Running, _server.State);
        Assert.NotEqual(pid, _server.Config.Pid);
        Assert.True(Logged("ще 15 хв") && Logged("ще 5 хв") && Logged("ще 1 хв"));
        Assert.Equal([("перед оновленням", ServerState.Installing)], _backups.Made);
        Assert.Equal(2, SteamCmd.InstalledBuild(_server.Dir));
        Assert.Equal(["stopped: Сервер зупинено.", "updated: Rust оновлено до збірки 2, а uMod до версії 2.0.", "started: Сервер готовий."], _events);
    }

    [Fact]
    public async Task Countdown_can_be_cancelled()
    {
        await Run();
        var pid = _server.Config.Pid;
        await _updates.StartAsync(_server, new(), default);
        await Until(() => Logged("Server update in 15 min."));
        await _updates.CancelAsync(_server, "Скасовано");
        await _updates.Background;
        Assert.Equal((pid, ServerState.Running, 0), (_server.Config.Pid, _server.State, _steam.Installs));
        Assert.True(Logged("Повідомлення гравцям: Скасовано"));
        Assert.Empty(_events);
        await Assert.ThrowsAsync<PanelException>(() => _updates.CancelAsync(_server, null));
    }

    [Fact]
    public async Task Stopped_server_stays_stopped_and_only_umod_can_be_updated()
    {
        _steam.Latest = new(1, DateTime.UtcNow.AddDays(-9));
        await Scheduled(new(Oxide: false));
        Assert.Equal(0, _oxide.Installs);
        await Scheduled(new(Backup: false));
        Assert.Equal((ServerState.Stopped, "2.0", 0, 1), (_server.State, _server.Config.OxideVersion, _steam.Installs, _oxide.Installs));
        Assert.Equal(["updated: uMod оновлено до версії 2.0."], _events);
    }

    [Fact]
    public async Task Waits_for_umod_but_not_forever()
    {
        _oxide.Published = DateTime.UtcNow.AddDays(-9);
        _steam.Latest = new(2, DateTime.UtcNow.AddHours(-10));
        await Scheduled();
        Assert.True(Logged("новий uMod ще не вийшов"));
        Assert.Equal(0, _steam.Installs);
        await Scheduled(Now with { WaitHours = 8 });
        Assert.Equal(1, _steam.Installs);
    }

    [Fact]
    public async Task Umod_released_just_before_rust_counts_as_new()
    {
        _steam.Latest = new(2, DateTime.UtcNow.AddMinutes(-5));
        _oxide.Published = DateTime.UtcNow.AddMinutes(-20);
        await Scheduled();
        Assert.Equal(1, _steam.Installs);
    }

    [Fact]
    public async Task Very_fresh_umod_waits_for_its_rust()
    {
        _steam.Latest = new(1, DateTime.UtcNow.AddDays(-9));
        _oxide.Published = DateTime.UtcNow.AddMinutes(-5);
        await Scheduled();
        Assert.Equal(0, _oxide.Installs);
    }

    [Theory]
    [InlineData("steam")] [InlineData("oxide")] [InlineData("disk")]
    public async Task Nothing_is_touched_when_preparation_fails(string reason)
    {
        _steam.Offline = reason == "steam";
        _oxide.Offline = reason == "oxide";
        if (reason == "disk") _updates = Service(freeGb: 2);
        await Run();
        var pid = _server.Config.Pid;
        await Assert.ThrowsAsync<PanelException>(() => Scheduled());
        Assert.Equal((pid, ServerState.Running, 0), (_server.Config.Pid, _server.State, _steam.Installs));
        await Assert.ThrowsAsync<PanelException>(() => Scheduled()); // робота не «зависла»: причина та сама, а не «вже триває»
        Assert.False(Logged("вже триває"));
    }

    [Fact]
    public async Task Failed_backup_brings_old_version_back()
    {
        _backups.Fails = true;
        await Run();
        var e = await Assert.ThrowsAsync<PanelException>(() => Scheduled());
        Assert.Contains("диск заповнено", e.Message);
        Assert.Equal(0, _steam.Installs);
        await Until(() => _server.State == ServerState.Running);
        _pids.Add(_server.Config.Pid!.Value);
    }

    [Fact]
    public async Task Steam_failure_before_changes_brings_old_version_back()
    {
        _steam.OnInstall = _ => throw new PanelException("SteamCMD не зміг");
        await Run();
        await _updates.StartAsync(_server, Now, default);
        await _updates.Background;
        Assert.Contains("failed: Оновлення: SteamCMD не зміг", _events);
        await Until(() => _server.State == ServerState.Running);
        _pids.Add(_server.Config.Pid!.Value);
    }

    [Fact]
    public async Task Interrupted_rust_update_is_not_started_until_reinstalled()
    {
        _steam.OnInstall = dir => { Manifest(dir, 1, 1030); throw new PanelException("звʼязок зник"); };
        await Run();
        var e = await Assert.ThrowsAsync<BrokenInstallException>(() => Scheduled());
        Assert.Contains("звʼязок зник", e.Message);
        Assert.Equal(ServerState.NotInstalled, _server.State);
        Assert.Throws<PanelException>(_server.Start);
        Assert.DoesNotContain(_events, x => x.StartsWith("updated"));
        _steam.OnInstall = null;
        await _server.InstallAsync();
        Assert.Equal(ServerState.Stopped, _server.State);
    }

    [Fact]
    public async Task Rust_without_umod_is_not_started()
    {
        _oxide.InstallFails = true;
        await Run();
        await Assert.ThrowsAsync<BrokenInstallException>(() => Scheduled());
        Assert.Equal(ServerState.Stopped, _server.State);
        Assert.Null(_server.Config.Pid);
    }

    [Fact]
    public async Task Broken_harmony_mods_are_reported()
    {
        // Імітація пише цей рядок під час запуску, якщо поруч є такий файл.
        File.WriteAllText(Path.Combine(_server.Dir, "startup.txt"), "[HarmonyLoader com.facepunch.rust_dedicated.Kits] Failed to patch all hooks: test");
        await Run();
        await Scheduled();
        _pids.Add(_server.Config.Pid!.Value);
        Assert.Contains("failed: Після оновлення не працюють Harmony-моди Kits. Оновіть або вимкніть їх на вкладці «Моди».", _events);
    }
}
