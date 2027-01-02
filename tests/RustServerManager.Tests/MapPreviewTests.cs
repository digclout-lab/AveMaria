using System.Diagnostics;
using System.Text.Json;
using RustServerManager.Panel;

public sealed class MapPreviewTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly ConfigStore _store;
    readonly ServerManager _servers;
    readonly ServerInstance _server;
    readonly MapRenderService _maps;

    public MapPreviewTests()
    {
        _store = new ConfigStore(_root);
        var fake = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "FakeRust", "bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net11.0"));
        Directory.CreateDirectory(Path.Combine(_store.ServerDir("test"), "Bundles"));
        Directory.CreateDirectory(Path.Combine(_store.ServerDir("test"), "HarmonyMods"));
        File.WriteAllText(Path.Combine(_store.ServerDir("test"), "Bundles", "game.bundle"), "гра");
        foreach (var f in Directory.GetFiles(fake)) File.Copy(f, Path.Combine(_store.ServerDir("test"), Path.GetFileName(f)));
        _store.Save(new ServerConfig { Id = "test", RconPassword = "secret", Installed = true, Settings = new() { Name = "Тест", Cores = [0, 1], MemoryMb = 2048 } });
        _servers = new ServerManager(_store, new FakeSteam(_store), new FakeOxide(_store));
        _server = _servers.Get("test");
        _maps = Open();
    }

    MapRenderService Open() => new(_store, _servers) { FreeMb = () => 64000 };
    string Cache => Path.Combine(_store.CacheDir, "maps");
    string[] Stages => Directory.GetDirectories(Cache, "work-*");
    Process[] Games => Process.GetProcessesByName("RustDedicated").Where(p => { try { return p.MainModule!.FileName.StartsWith(_root); } catch { return false; } }).ToArray();

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 1200 && !done(); i++) await Task.Delay(50);
        Assert.True(done(), "Не дочекалися");
    }

    MapJob[] Jobs => JsonSerializer.SerializeToElement(_maps.View(_server)).GetProperty("jobs").Deserialize<MapJob[]>()!;

    [Fact]
    public async Task Draws_once_and_leaves_the_server_untouched()
    {
        var before = Directory.GetFileSystemEntries(_server.Dir, "*", SearchOption.AllDirectories).Order().ToArray();
        var map = await _maps.RenderAsync(_server, 777, 1000, null, default);

        Assert.Equal((777, 1000, 3000), (map.Seed, map.Size, map.Pixels));
        Assert.True(File.Exists(_maps.ImagePath(map.Key)));
        Assert.Equal(3, map.Monuments.Count);
        Assert.Equal(new Monument("Launch Site", "Building", "assets/monument/launch_site_1.prefab", -430.28, 419.12), map.Monuments[0]);
        Assert.Equal("Ice Lake 4", map.Monuments[2].Name);
        Assert.Empty(Stages);
        Assert.Empty(Games);
        Assert.Equal(before, Directory.GetFileSystemEntries(_server.Dir, "*", SearchOption.AllDirectories).Order());
        Assert.Equal("гра", File.ReadAllText(Path.Combine(_server.Dir, "Bundles", "game.bundle")));

        var again = _maps.Begin(_server, 777, 1000, " { } "); // порожні налаштування те саме, що жодних
        // Порядок полів налаштувань на картинку не впливає, а самі налаштування впливають.
        var rivers = await _maps.RenderAsync(_server, 777, 1000, """{"Rivers":false,"MainRoads":true}""", default);
        Assert.NotEqual(map.Key, rivers.Key);
        Assert.Equal(rivers.Key, (await _maps.RenderAsync(_server, 777, 1000, """{ "MainRoads": true, "Rivers": false }""", default)).Key);
        Assert.Equal(("done", map.Key), (again.State, again.Result!.Key));
    }

    [Fact]
    public void Reads_the_table_of_the_real_game()
    {
        var list = MapRenderService.ParseMonuments("""
            type       name                    prefab                                                                                 pos
            Roadside   Oxum's Gas Station      assets/bundled/prefabs/autospawn/monument/roadside/gas_station_1.prefab                (707.18, 11.90, -551.55)
            Building   Substation              assets/bundled/prefabs/autospawn/power substations/small/power_sub_small_1.prefab      (1170.29, 22.92, 509.04)
            Radtown    Abandoned Military Base assets/bundled/prefabs/autospawn/monument/military_bases/desert_military_base_c.prefab (580.42, 28.03, -904.94)
            """);
        Assert.Equal(["Oxum's Gas Station", "Substation", "Abandoned Military Base"], list.Select(m => m.Name));
        Assert.EndsWith("/power substations/small/power_sub_small_1.prefab", list[1].Prefab);
        Assert.Equal((580.42, -904.94), (list[2].X, list[2].Z));
    }

    [Fact]
    public async Task Queues_and_cancels_without_leftovers()
    {
        var first = _maps.Begin(_server, 14, 1000, null); // ніколи не домалюється
        var second = _maps.Begin(_server, 5, 1000, null);
        Assert.Equal(first.Id, _maps.Begin(_server, 14, 1000, null).Id);
        await Until(() => Jobs[0].State == "generating");
        Assert.Equal("queued", Jobs[1].State);
        Assert.Single(Games);

        _maps.Cancel(first.Id);
        await Until(() => Jobs.Single(j => j.Id == second.Id).State == "done");
        Assert.Equal("cancelled", Jobs[0].State);
        Assert.Empty(Stages);
        Assert.Empty(Games);
    }

    [Fact]
    public async Task Caller_can_cancel()
    {
        using var stop = new CancellationTokenSource(3000);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _maps.RenderAsync(_server, 14, 1000, null, stop.Token));
        Assert.Empty(Stages);
        Assert.Empty(Games);
    }

    [Fact]
    public async Task Reports_a_crash_and_keeps_the_log()
    {
        var e = await Assert.ThrowsAsync<PanelException>(() => _maps.RenderAsync(_server, 13, 1000, null, default));
        Assert.Contains("несподівано завершилася", e.Message);
        Assert.True(File.Exists(Path.Combine(Cache, "last-error.log")));
        Assert.Empty(Stages);
    }

    [Fact]
    public async Task Gives_way_to_an_update()
    {
        var render = _maps.RenderAsync(_server, 14, 1000, null, default);
        await Until(() => Jobs[0].State == "generating");
        var update = new TaskCompletionSource();
        var work = _server.WhileStoppedAsync("Оновлення", _ => update.Task);
        Assert.Contains("змінює файли", (await Assert.ThrowsAsync<PanelException>(() => render)).Message);
        await Assert.ThrowsAsync<PanelException>(() => _maps.RenderAsync(_server, 1, 1000, null, default));
        update.SetResult();
        await work;
    }

    [Fact]
    public async Task Closing_the_panel_stops_the_game()
    {
        _maps.Begin(_server, 14, 1000, null);
        await Until(() => Jobs[0].State == "generating");
        _maps.Dispose();
        Assert.Empty(Games);
        Assert.Empty(Stages);
    }

    [Fact]
    public async Task Removes_what_a_killed_panel_left_behind()
    {
        var work = Directory.CreateDirectory(Path.Combine(Cache, "work-1-1")).FullName;
        Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{work}\\Bundles\" \"{_server.Dir}\\Bundles\"") { CreateNoWindow = true })!.WaitForExit();
        Assert.True(File.Exists(Path.Combine(work, "Bundles", "game.bundle")));
        using var _ = Open();
        Assert.Empty(Stages);
        Assert.True(File.Exists(Path.Combine(_server.Dir, "Bundles", "game.bundle")));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Other_settings_give_another_picture()
    {
        var plain = await _maps.RenderAsync(_server, 7, 1000, null, default);
        var custom = await _maps.RenderAsync(_server, 7, 1000, """{ "Rivers": false }""", default);
        Assert.NotEqual(plain.Key, custom.Key);
        Assert.NotEqual(plain.Basis, custom.Basis);
        _maps.Delete(plain.Key);
        Assert.Throws<PanelException>(() => _maps.ImagePath(plain.Key));
    }

    [Theory]
    [InlineData(0, 1000, null)]
    [InlineData(1, 999, null)]
    [InlineData(1, 6001, null)]
    [InlineData(1, 1000, "[1]")]
    [InlineData(1, 1000, "{")]
    public void Rejects_wrong_input(int seed, int size, string? config) => Assert.Throws<PanelException>(() => { _maps.Begin(_server, seed, size, config); });

    [Fact]
    public void Refuses_when_memory_is_short()
    {
        using var maps = new MapRenderService(_store, _servers) { FreeMb = () => 2000 };
        Assert.Contains("Замало вільної памʼяті", Assert.Throws<PanelException>(() => { maps.Begin(_server, 1, 1000, null); }).Message);
        Assert.Empty(Stages);
    }

    [Theory]
    [InlineData("../../config/test")]
    [InlineData("0123456789abcdef012g")]
    public void Key_cannot_leave_the_cache(string key)
    {
        Assert.Throws<PanelException>(() => _maps.ImagePath(key));
        _maps.Delete(key);
        Assert.True(File.Exists(Path.Combine(_store.ConfigDir, "test.json")));
    }

    [Fact]
    public async Task Running_server_draws_its_own_map()
    {
        await Assert.ThrowsAsync<PanelException>(() => _maps.RenderLiveAsync(_server));
        _server.Start();
        await Until(() => _server.State == ServerState.Running);
        var map = await _maps.RenderLiveAsync(_server);
        Assert.True(map.Live);
        Assert.Equal((1, 3500), (map.Seed, map.Size));
        Assert.Empty(Directory.GetFiles(_server.Dir, "map_*.png"));
        Assert.Equal(map.Created, (await _maps.RenderLiveAsync(_server)).Created);
        await _server.StopAsync();
    }

    public void Dispose()
    {
        _maps.Dispose();
        foreach (var p in Games) p.Kill();
        _servers.Dispose();
        for (var i = 0; i < 20; i++)
            try { Directory.Delete(_root, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(250); }
    }
}
