using System.IO.Compression;
using System.Text;
using AveMaria.Panel;

public sealed class BackupTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly ConfigStore _store;
    readonly ServerManager _servers;
    readonly BackupService _backups;
    readonly ServerInstance _server;

    public BackupTests()
    {
        _store = new ConfigStore(_root);
        _store.Save(new ServerConfig
        {
            Id = "a", RconPassword = "дуже-таємно", Installed = true, OxideVersion = "2.0",
            Settings = new() { Name = "A", Cores = [0], Seed = 11, WorldSize = 2000, LevelUrl = "http://x/y.map" }
        });
        Write("RustDedicated.exe", "гра");
        Write("server/avemaria/map.sav", "світ1");
        Write("server/avemaria/cfg/server.cfg", "cfg1");
        Write("oxide/plugins/A.cs", "plugin");
        Write("HarmonyMods-disabled/Off.dll", "off");
        Write("HarmonyMods-sources.json", "{}");
        Write("HarmonyConfig/Kits/config.json", "kits1");
        _servers = new ServerManager(_store, new FakeSteam(_store), new FakeOxide(_store));
        _backups = new BackupService(_store, _servers);
        _server = _servers.Get("a");
    }

    public void Dispose() { _backups.Dispose(); _servers.Dispose(); Directory.Delete(_root, true); }

    string At(string path) => Path.Combine(_store.ServerDir("a"), path);
    void Write(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(At(path))!); File.WriteAllText(At(path), text); }
    string Folder => Path.Combine(_root, "backups", "a");
    Task<BackupInfo> Create(string reason = "manual") => _backups.CreateAsync(_server, reason, default);
    string? Error => (string?)_backups.View("a").GetType().GetProperty("error")!.GetValue(_backups.View("a"));

    [Fact]
    public async Task Copy_has_data_but_no_game_files_junk_or_password()
    {
        foreach (var junk in new[] { "map.sav.1", "map.navmesh", "map_occlusion_3.dat", "Log.EAC.txt", "command_history/x.log" }) Write("server/avemaria/" + junk, "x");
        Write("oxide/logs/x.txt", "x");
        var b = await Create("wipe");
        using var zip = ZipFile.OpenRead(Path.Combine(Folder, b.File));
        Assert.Equal(["HarmonyConfig/Kits/config.json", "HarmonyMods-disabled/Off.dll", "HarmonyMods-sources.json", "avemaria-backup.json",
            "oxide/plugins/A.cs", "server/avemaria/cfg/server.cfg", "server/avemaria/map.sav"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        using var manifest = new StreamReader(zip.GetEntry("avemaria-backup.json")!.Open());
        Assert.DoesNotContain("RconPassword", manifest.ReadToEnd());
        Assert.Equal(("wipe", 11, 2000, "2.0", false), (b.Reason, b.Seed, b.WorldSize, b.OxideVersion, b.Broken));
        Assert.Equal([b], _backups.List("a"));
        Assert.Single(Directory.GetFiles(Folder)); // тимчасових файлів не лишилося
    }

    [Fact]
    public async Task Restore_returns_everything_and_keeps_ports_and_name()
    {
        var born = new DateTime(2026, 12, 3, 19, 0, 0, DateTimeKind.Utc);
        File.SetCreationTimeUtc(At("server/avemaria/map.sav"), born);
        var b = await Create();
        Write("server/avemaria/map.sav", "світ2");
        Write("server/avemaria/new.sav", "пізніше");
        Write("oxide/data/later.json", "пізніше");
        Write("oxide/logs/x.txt", "журнал");
        File.Delete(At("HarmonyMods-disabled/Off.dll"));
        _servers.Update("a", _server.Config.Settings with { Name = "Б", Seed = 5, WorldSize = 3000, LevelUrl = "", MemoryMb = 4096, GamePort = 30000 });

        await _backups.StartRestore(_server, b.File, false);
        Assert.Null(Error);
        Assert.Equal("світ1", File.ReadAllText(At("server/avemaria/map.sav")));
        Assert.Equal(born, File.GetCreationTimeUtc(At("server/avemaria/map.sav")));
        Assert.Equal("off", File.ReadAllText(At("HarmonyMods-disabled/Off.dll")));
        Assert.False(File.Exists(At("server/avemaria/new.sav")) || Directory.Exists(At("oxide/data")));
        Assert.True(File.Exists(At("oxide/logs/x.txt")) && File.Exists(At("RustDedicated.exe")));
        Assert.False(Directory.Exists(At(".avemaria-restore")));
        var s = _server.Config.Settings;
        Assert.Equal(("Б", 11, 2000, "http://x/y.map", 4096, 30000), (s.Name, s.Seed, s.WorldSize, s.LevelUrl, s.MemoryMb, s.GamePort));

        // Копія стану перед відновленням дає змогу передумати.
        var before = _backups.List("a").Single(x => x.Reason == "restore");
        await _backups.StartRestore(_server, before.File, false);
        Assert.Equal("світ2", File.ReadAllText(At("server/avemaria/map.sav")));
        Assert.Equal(5, _server.Config.Settings.Seed);
    }

    [Fact]
    public async Task Failed_restore_changes_nothing()
    {
        var b = await Create();
        Write("server/avemaria/map.sav", "світ2");
        _servers.Update("a", _server.Config.Settings with { Seed = 5 });
        var events = new List<string>();
        _servers.Event += (_, kind, text) => events.Add(kind);
        // HarmonyConfig замінюється одним з останніх: світ і плагіни на той час уже переставлено.
        using (new FileStream(At("HarmonyConfig/Kits/config.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            await _backups.StartRestore(_server, b.File, false);
        Assert.StartsWith("Відновлення не вдалося: ", Error);
        Assert.Equal(["failed"], events);
        Assert.Equal("світ2", File.ReadAllText(At("server/avemaria/map.sav")));
        Assert.Equal("off", File.ReadAllText(At("HarmonyMods-disabled/Off.dll")));
        Assert.Equal("kits1", File.ReadAllText(At("HarmonyConfig/Kits/config.json")));
        Assert.Equal(5, _server.Config.Settings.Seed);
        Assert.Equal(ServerState.Stopped, _server.State);
        Assert.False(Directory.Exists(At(".avemaria-restore")));
    }

    [Fact]
    public void Swap_interrupted_by_power_loss_is_undone()
    {
        // Світ уже замінено, плагіни лише відсунуто, до HarmonyConfig не дійшло, HarmonyData раніше не було.
        Write(".avemaria-restore/old/server/avemaria/map.sav", "світ до");
        Write("server/avemaria/map.sav", "світ із копії");
        Directory.CreateDirectory(At(".avemaria-restore/old/oxide"));
        Directory.Move(At("oxide/plugins"), At(".avemaria-restore/old/oxide/plugins"));
        Write("HarmonyData/new.json", "з копії");
        Write(".avemaria-restore/swap.json", """
            {"Items":[{"Path":"server/avemaria","Had":true},{"Path":"oxide/plugins","Had":true},{"Path":"HarmonyConfig","Had":true},{"Path":"HarmonyData","Had":false}],
             "Settings":{"Level":"Procedural Map","Seed":77,"WorldSize":4000,"LevelUrl":""}}
            """);
        _backups.Recover(_server);
        Assert.Equal("світ до", File.ReadAllText(At("server/avemaria/map.sav")));
        Assert.Equal("plugin", File.ReadAllText(At("oxide/plugins/A.cs")));
        Assert.Equal("kits1", File.ReadAllText(At("HarmonyConfig/Kits/config.json")));
        Assert.False(Directory.Exists(At("HarmonyData")) || Directory.Exists(At(".avemaria-restore")));
        Assert.Equal((77, 4000), (_server.Config.Settings.Seed, _server.Config.Settings.WorldSize));
    }

    [Theory]
    [InlineData("../../evil.txt")]
    [InlineData("server/avemaria/../../../evil.txt")]
    [InlineData("server/avemaria/..\\..\\evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("server/avemaria/a:stream")]
    [InlineData("RustDedicated.exe")]
    [InlineData("oxide/plugins2/x.cs")]
    public async Task Foreign_paths_are_rejected(string evil)
    {
        var b = await Create();
        using (var zip = ZipFile.Open(Path.Combine(Folder, b.File), ZipArchiveMode.Update))
        using (var w = new StreamWriter(zip.CreateEntry(evil).Open())) w.Write("зло");
        await _backups.StartRestore(_server, b.File, false);
        Assert.Contains("файли, яких там не має бути", Error);
        Assert.Equal("гра", File.ReadAllText(At("RustDedicated.exe")));
        Assert.Empty(Directory.GetFiles(_root, "evil*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Bad_names_and_broken_files()
    {
        await Create();
        foreach (var name in new[] { "../a/x.zip", "..", "keep.txt", "x.zip", "a/b.zip" }) Assert.Throws<PanelException>(() => _backups.PathOf("a", name));
        File.WriteAllText(Path.Combine(Folder, "bad.zip"), "не архів");
        Assert.True(_backups.List("a").Single(b => b.File == "bad.zip").Broken);
        await _backups.StartRestore(_server, "bad.zip", false);
        Assert.Equal("Відновлення не вдалося: Файл копії пошкоджено.", Error);
        _backups.Delete("a", "bad.zip");
        Assert.Single(_backups.List("a"));
    }

    [Fact]
    public async Task Schedule_removes_only_its_own_old_copies()
    {
        _backups.SetKeep("a", 2);
        await Create();
        await Create("wipe");
        for (var i = 0; i < 4; i++) await _backups.ScheduledAsync(_server, default);
        Assert.Equal(["manual", "schedule", "schedule", "wipe"], _backups.List("a").Select(b => b.Reason).Order());
        Assert.Throws<PanelException>(() => _backups.SetKeep("a", 0));
    }

    [Fact]
    public async Task Only_one_copy_at_a_time_and_inside_long_work()
    {
        var first = _backups.StartCreate(_server);
        Assert.Throws<PanelException>(() => { _ = _backups.StartCreate(_server); });
        await first;
        // Вайп робить копію, коли вже тримає замок сервера.
        await _server.WhileStoppedAsync("Вайп", async ct => { await Task.WhenAll(_backups.CreateAsync(_server, "wipe", ct), _backups.CreateAsync(_server, "wipe", ct)); });
        Assert.Equal(3, _backups.List("a").Count);
    }

    [Fact]
    public async Task Database_is_copied_again_when_its_journal_restarts()
    {
        var (db, to) = (At("server/avemaria/p.db"), Path.Combine(_root, "part"));
        await File.WriteAllBytesAsync(db, [.. "SQLite format 3\0"u8, .. new byte[8 << 20]]);
        await File.WriteAllBytesAsync(db + "-wal", [1, .. new byte[99]]);
        // Гра тримає файли відкритими.
        using var game = new FileStream(db + "-wal", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var copy = BackupService.SnapshotAsync(db, to, default);
        game.Write([2]);
        game.Flush();
        Assert.Equal(["", "-wal"], await copy);
        Assert.Equal(2, (await File.ReadAllBytesAsync(to + "-wal"))[0]);
        // Гра закрила базу: журналу вже немає, і старий не має лишитися поруч зі знімком.
        game.Dispose();
        File.Delete(db + "-wal");
        Assert.Equal([""], await BackupService.SnapshotAsync(db, to, default));
        Assert.False(File.Exists(to + "-wal"));
    }
}

public sealed partial class ServerTests
{
    [Fact]
    public async Task Live_server_is_saved_copied_stopped_restored_and_started()
    {
        using var servers = new ServerManager(_store, new FakeSteam(_store), _oxide);
        _server.Dispose();
        _server = servers.Get("test");
        servers.Update("test", _server.Config.Settings with { MemoryMb = 2048 });
        using var backups = new BackupService(_store, servers);
        await Run();
        var b = await backups.CreateAsync(_server, "manual", default);
        var saved = File.ReadAllText(Path.Combine(_server.Dir, "server", "avemaria", "fake.sav"));
        await _server.CommandAsync("server.save");
        Assert.Throws<PanelException>(() => { _ = backups.StartRestore(_server, b.File, false); });
        await backups.StartRestore(_server, b.File, true);
        Assert.Equal(saved, File.ReadAllText(Path.Combine(_server.Dir, "server", "avemaria", "fake.sav")));
        _pids.Add(_server.Config.Pid!.Value);
        await Until(() => _server.State == ServerState.Running);
        await _server.StopAsync();
    }
}
