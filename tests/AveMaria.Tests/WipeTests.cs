using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using AveMaria.Panel;
using Microsoft.Extensions.Logging.Abstractions;

public sealed class WipeTests : IDisposable
{
    class FakeBackup : BackupService
    {
        public Action<ServerInstance> Work = _ => { };
        public int Count;
        public override Task<BackupInfo> CreateAsync(ServerInstance server, string reason, CancellationToken ct)
        {
            Work(server);
            Count++;
            return Task.FromResult(new BackupInfo("a.zip", DateTime.Now, 1, reason));
        }
    }

    static readonly string[] World =
    [
        "proceduralmap.3500.777.291.map", "proceduralmap.3500.777.291.sav", "proceduralmap.3500.777.291.sav.1", "proceduralmap.3500.777.291.navmesh",
        "proceduralmap.3500.777.291_occlusion_3.dat", "proceduralmap.3500.777.291_oceanpatrol_1.dat", "proceduralmap.4000.5.290.sav", "My Map.291.sav",
        "sv.files.291.db", "sv.files.291.db-wal", "sv.files.291.db-shm", "player.deaths.20.db", "player.deaths.20.db-wal"
    ];
    static readonly string[] Blueprints = ["player.blueprints.20.db", "player.blueprints.20.db-wal", "player.blueprints.20.db-shm"];
    static readonly string[] Kept =
    [
        "companion.id", "player.tokens.db", "player.tokens.db-wal", "player.identities.20.db", "player.states.291.db", "relationship.291.db", "clans.291.db",
        "sv.ugc_moderation.291.db", "nexus.1.db", "My Map_123456.map", "avemaria-world.json", "cfg/users.cfg", "cfg/bans.cfg", "cfg/old.sav"
    ];

    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly ConfigStore _store;
    readonly ServerManager _servers;
    readonly FakeBackup _backup = new();
    readonly WipeService _wipes;
    readonly List<string> _events = [];
    int _pid;

    public WipeTests()
    {
        _store = new ConfigStore(_root);
        var ports = Enumerable.Range(0, 4).Select(_ => new TcpListener(IPAddress.Loopback, 0)).ToList();
        ports.ForEach(p => p.Start());
        var n = ports.Select(p => ((IPEndPoint)p.LocalEndpoint).Port).ToArray();
        ports.ForEach(p => p.Stop());
        var fake = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "FakeRust", "bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net11.0"));
        Directory.CreateDirectory(_store.ServerDir("a"));
        foreach (var f in Directory.GetFiles(fake)) File.Copy(f, Path.Combine(_store.ServerDir("a"), Path.GetFileName(f)));
        _store.Save(new ServerConfig
        {
            Id = "a", RconPassword = "x", Installed = true,
            Settings = new() { Name = "A", GamePort = n[0], QueryPort = n[1], RconPort = n[2], AppPort = n[3], Cores = [0], MemoryMb = 2048, Seed = 777, AutoRestart = false }
        });
        _servers = new ServerManager(_store, new FakeSteam(_store), new FakeOxide(_store));
        _servers.Event += (_, kind, text) => { lock (_events) _events.Add($"{kind} {text}"); };
        _wipes = new WipeService(_store, _servers, _backup) { Minute = TimeSpan.FromMilliseconds(300) };
        foreach (var f in World.Concat(Blueprints).Concat(Kept)) Put("server/avemaria/" + f);
    }

    ServerInstance Server => _servers.Get("a");
    string Full(string name) => Path.Combine(Server.Dir, name);
    void Put(string name) { Directory.CreateDirectory(Path.GetDirectoryName(Full(name))!); File.WriteAllText(Full(name), "x"); }
    string[] Left(IEnumerable<string> names) => [.. names.Where(f => File.Exists(Full("server/avemaria/" + f)))];
    Task Wipe(WipeOptions o) => _wipes.RunAsync(Server, o, 0, "", default);

    async Task Run()
    {
        Server.Start();
        await Until(() => Server.State == ServerState.Running);
        _pid = Server.Config.Pid!.Value;
    }

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 600 && !done(); i++) await Task.Delay(50);
        Assert.True(done(), "Не дочекалися");
    }

    public void Dispose()
    {
        foreach (var pid in new[] { _pid, Server.Config.Pid ?? 0 }.Where(p => p > 0))
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.ProcessName == "RustDedicated") { p.Kill(); p.WaitForExit(); }
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        _servers.Dispose();
        for (var i = 0; ; i++)
            try { Directory.Delete(_root, true); break; }
            catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }

    [Fact]
    public async Task Map_wipe_keeps_blueprints_and_identity()
    {
        await Wipe(new() { Seed = "value", Value = 42, Size = 2000 });
        Assert.Empty(Left(World));
        Assert.Equal(Blueprints, Left(Blueprints));
        Assert.Equal(Kept, Left(Kept));
        Assert.Equal((42, 2000), (Server.Config.Settings.Seed, Server.Config.Settings.WorldSize));
        Assert.Equal(1, _backup.Count);
        Assert.Equal(["wiped Вайп карти. Seed 42, розмір 2000."], _events);
        Assert.Empty(Directory.GetDirectories(Server.Dir, ".wipe-*"));
        Assert.Equal(ServerState.Stopped, Server.State); // не працював, тож і не запускаємо
    }

    [Fact]
    public async Task Running_server_is_stopped_and_started_again()
    {
        await Run();
        var inside = ServerState.Running;
        _backup.Work = s => inside = s.State;
        await Wipe(new() { Seed = "same", Blueprints = true });
        Assert.Equal(ServerState.Installing, inside); // під час копії ніхто не запустить сервер
        Assert.Empty(Left([.. World, .. Blueprints]));
        Assert.Equal(777, Server.Config.Settings.Seed);
        await Until(() => Server.State == ServerState.Running);
        Assert.NotEqual(_pid, Server.Config.Pid);
    }

    [Fact]
    public async Task Failed_backup_cancels_everything_and_server_starts_again()
    {
        await Run();
        _backup.Work = _ => throw new PanelException("диск повний");
        _wipes.Start("a", new("A", new()));
        await Until(() => _events.Any(e => e.StartsWith("failed")));
        Assert.Contains("диск повний", _events.Single(e => e.StartsWith("failed")));
        Assert.Equal(World, Left(World));
        Assert.Equal(777, Server.Config.Settings.Seed);
        await Until(() => Server.State == ServerState.Running);
        Assert.DoesNotContain(_events, e => e.StartsWith("wiped"));
    }

    [Fact]
    public async Task Locked_file_returns_everything_back()
    {
        var files = World.Select(f => Full("server/avemaria/" + f)).ToList();
        using (File.Open(files[^1], FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAsync<PanelException>(() => WipeFiles.RemoveAsync(Server.Dir, files, () => Assert.Fail("рано"), attempts: 2));
        Assert.Equal(World, Left(World));
        await Assert.ThrowsAsync<PanelException>(() => WipeFiles.RemoveAsync(Server.Dir, files, () => throw new PanelException("налаштування"), attempts: 2));
        Assert.Equal(World, Left(World));
        Assert.Empty(Directory.GetDirectories(Server.Dir, ".wipe-*"));
    }

    [Fact]
    public async Task Queue_is_used_in_order_then_random()
    {
        _wipes.SetQueue("a", [new(11), new(22, 4500)]);
        await Wipe(new() { Seed = "queue" });
        Assert.Equal((11, 3500), (Server.Config.Settings.Seed, Server.Config.Settings.WorldSize));
        await Wipe(new() { Seed = "queue" });
        Assert.Equal((22, 4500), (Server.Config.Settings.Seed, Server.Config.Settings.WorldSize));
        Assert.Empty(_wipes.Queue("a"));
        await Wipe(new() { Seed = "queue" });
        Assert.NotEqual(22, Server.Config.Settings.Seed);
        Assert.Throws<PanelException>(() => _wipes.SetQueue("a", [new(-1)]));
        Assert.Throws<PanelException>(() => _wipes.SetQueue("a", [new(1, 900)]));
    }

    [Fact]
    public async Task Own_map_keeps_seed_and_queue()
    {
        Server.Update(c => c with { Settings = c.Settings with { LevelUrl = "https://example.com/My%20Map.map" } });
        _wipes.SetQueue("a", [new(11)]);
        await Wipe(new() { Seed = "queue" });
        Assert.Equal(777, Server.Config.Settings.Seed);
        Assert.Single(_wipes.Queue("a"));
        Assert.Empty(Left(World));
    }

    [Fact]
    public async Task Plugin_data_only_from_the_data_folders()
    {
        Put("oxide/data/Economics.json");
        Put("oxide/data/oxide.users.data");
        Put("oxide/config/Economics.json");
        for (var i = 0; i < 40; i++) Put($"oxide/data/Backpacks/{i}.json");
        Put("HarmonyConfig/permissions.json");
        Put("HarmonyConfig/ServerRewards/config.json");
        Put("HarmonyConfig/ServerRewards/data/ServerRewards/player_balances.json");
        Put("HarmonyConfig/ServerRewards/data/ServerRewards/products.json");
        Put("HarmonyConfig/Kits/player_data.json");
        Put("HarmonyConfig/Kits/state.json");
        var data = WipeFiles.Data(Server.Dir);
        Assert.Equal(
        [
            "HarmonyConfig/Kits/player_data.json", "HarmonyConfig/ServerRewards/data/ServerRewards/player_balances.json",
            "HarmonyConfig/ServerRewards/data/ServerRewards/products.json", "oxide/data/Backpacks", "oxide/data/Economics.json"
        ], data.Select(d => d.Path));
        Assert.Equal(40, data.Single(d => d.Path.EndsWith("Backpacks")).Files);
        Assert.EndsWith("products.json", data.Single(d => d.Setup).Path);

        await Wipe(new() { Data = ["oxide/data/Backpacks", "oxide/data/Backpacks/1.json", "HarmonyConfig/Kits/player_data.json", "oxide/data/Gone.json"] });
        Assert.False(Directory.Exists(Full("oxide/data/Backpacks")) || File.Exists(Full("HarmonyConfig/Kits/player_data.json")));
        Assert.True(File.Exists(Full("oxide/data/Economics.json")));

        foreach (var bad in new[] { "", ".", "oxide/data", "oxide/data/", "oxide/data/../config/Economics.json", "oxide/data/oxide.users.data", "../../config/a.json", "C:/Windows/win.ini", "HarmonyConfig/permissions.json", "HarmonyConfig/Kits/config.json", "server/avemaria/cfg/users.cfg", "oxide/data/a\0b" })
            Assert.Throws<PanelException>(() => WipeFiles.DataPath(Server.Dir, bad));
    }

    [Fact]
    public async Task Warning_can_be_cancelled_and_second_wipe_is_refused()
    {
        await Run();
        _wipes.Start("a", new("A", new(), 15, "Вайп через {0} хв."));
        Assert.Throws<PanelException>(() => _wipes.Start("a", new("A", new())));
        await Until(() => Server.Log.Snapshot().Any(l => l.Text.Contains("Вайп через 15 хв.")));
        _wipes.Cancel("a");
        await Until(() => Server.Log.Snapshot().Any(l => l.Text == "Вайп скасовано."));
        Assert.Equal(ServerState.Running, Server.State);
        Assert.Equal(World, Left(World));
        Assert.Throws<PanelException>(() => _wipes.Cancel("a"));

        _wipes.Start("a", new("A", new() { Backup = false }, 5, "Вайп через {0} хв."));
        await Until(() => Left(World).Length == 0);
        Assert.Equal(["15", "5", "1"], Server.Log.Snapshot().Where(l => l.Text.Contains("Вайп через")).Select(l => l.Text.Split(' ')[^2]));
        Assert.Equal(0, _backup.Count);
    }

    [Fact]
    public void Wrong_requests_are_rejected()
    {
        Assert.Throws<PanelException>(() => _wipes.Start("a", new("інша", new())));
        Assert.Throws<PanelException>(() => _wipes.Start("a", new("A", new() { Seed = "value" })));
        Assert.Throws<PanelException>(() => _wipes.Start("a", new("A", new() { Seed = "щось" })));
        Assert.Throws<PanelException>(() => _wipes.Start("a", new("A", new() { Size = 7000 })));
        Assert.Throws<PanelException>(() => _wipes.Start("a", new("A", new() { Data = ["../b"] })));
        Assert.Equal(World, Left(World));
    }

    [Fact]
    public async Task Schedule_runs_only_on_the_first_thursday()
    {
        var scheduler = new Scheduler(_store, _servers, NullLogger<Scheduler>.Instance);
        scheduler.Handle("wipe", _wipes.RunScheduledAsync, WipeService.Runs);
        var options = (JsonObject)JsonSerializer.SerializeToNode(new { firstThursday = true, seed = "value", value = 9, backup = true })!;
        ScheduleItem Item(params int[] days) => new() { Kind = "wipe", Time = "19:00", Days = days, Options = options, Warn = true };
        Assert.Throws<PanelException>(() => scheduler.Save("a", Item(1))); // понеділок ніколи не четвер
        scheduler.Save("a", Item(4));

        var next = JsonSerializer.SerializeToNode(scheduler.List("a"))![0]!["next"]!.GetValue<DateTime>();
        Assert.True(next is { DayOfWeek: DayOfWeek.Thursday, Day: <= 7, Hour: 19 });
        Assert.InRange(next, DateTime.Now, DateTime.Now.AddDays(36));
        await Task.WhenAll(scheduler.Tick(next.AddSeconds(1), default));
        Assert.Equal(9, Server.Config.Settings.Seed);

        // У другий четвер немає ні вайпу, ні попередження.
        Put("server/avemaria/" + World[0]);
        Assert.Empty(scheduler.Tick(next.AddDays(7).AddMinutes(-5), default));
        Assert.Empty(scheduler.Tick(next.AddDays(7).AddSeconds(1), default));
        Assert.Single(Left(World));
        Assert.Throws<PanelException>(() => scheduler.Save("a", Item(4) with { Options = new() { ["data"] = "x" } }));
    }
}
