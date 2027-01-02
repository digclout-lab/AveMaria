using RustServerManager.Panel;
using Microsoft.Extensions.Logging.Abstractions;

public sealed class SchedulerTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly ConfigStore _store;
    readonly ServerManager _servers;
    readonly List<string> _ran = [];

    public SchedulerTests()
    {
        _store = new ConfigStore(_root);
        _store.Save(new ServerConfig { Id = "a", RconPassword = "x", Settings = new() { Name = "A", Cores = [0] } });
        _servers = new ServerManager(_store, new FakeSteam(_store), new FakeOxide(_store));
    }

    public void Dispose() { _servers.Dispose(); Directory.Delete(_root, true); }

    Scheduler Open()
    {
        var s = new Scheduler(_store, _servers, NullLogger<Scheduler>.Instance);
        s.Handle("test", (server, _, _) => { _ran.Add(server.Config.Id); return Task.CompletedTask; });
        return s;
    }

    static readonly DateTime Friday = new(2027, 1, 1, 12, 0, 0);

    [Fact]
    public void Next_run_respects_days_and_time()
    {
        var item = new ScheduleItem { Time = "05:00" };
        Assert.Equal(new DateTime(2027, 1, 2, 5, 0, 0), Scheduler.Next(item, Friday));
        Assert.Equal(new DateTime(2027, 1, 1, 13, 30, 0), Scheduler.Next(item with { Time = "13:30" }, Friday));
        Assert.Equal(new DateTime(2027, 1, 7, 5, 0, 0), Scheduler.Next(item with { Days = [4] }, Friday)); // четвер
        Assert.Equal(new DateTime(2027, 1, 8, 12, 0, 0), Scheduler.Next(item with { Time = "12:00", Days = [5] }, Friday)); // саме зараз: наступного тижня
    }

    [Fact]
    public async Task Runs_once_skips_and_does_not_catch_up()
    {
        var s = Open();
        var item = s.Save("a", new() { Kind = "test", Time = DateTime.Now.AddHours(1).ToString("HH:mm") });
        var next = Scheduler.Next(item, DateTime.Now);
        Assert.Empty(s.Tick(next.AddSeconds(-1), default));
        await Task.WhenAll(s.Tick(next.AddSeconds(1), default));
        Assert.Empty(s.Tick(next.AddSeconds(2), default));
        Assert.Equal(["a"], _ran);

        s = Open(); // після перезапуску панелі розклад лишається
        s.ToggleSkip("a", item.Id);
        Assert.Empty(s.Tick(next.AddSeconds(1), default));
        Assert.Empty(s.Tick(next.AddDays(1).AddHours(1), default)); // запізно, ПК спав
        await Task.WhenAll(s.Tick(next.AddDays(2).AddSeconds(1), default));
        Assert.Equal(2, _ran.Count);
    }

    [Fact]
    public void Wrong_values_are_rejected()
    {
        var s = Open();
        Assert.Throws<PanelException>(() => s.Save("a", new() { Kind = "test", Time = "25:00" }));
        Assert.Throws<PanelException>(() => s.Save("a", new() { Kind = "test", Days = [7] }));
        Assert.Throws<PanelException>(() => s.Save("a", new() { Kind = "невідома" }));
        Assert.Throws<PanelException>(() => s.Save("немає", new() { Kind = "test" }));
    }

    [Fact]
    public async Task Failed_action_is_reported()
    {
        var s = Open();
        s.Handle("bad", (_, _, _) => throw new PanelException("причина"));
        var seen = new List<string>();
        _servers.Event += (_, kind, text) => seen.Add($"{kind} {text}");
        var item = s.Save("a", new() { Kind = "bad", Time = DateTime.Now.AddHours(1).ToString("HH:mm") });
        s.Tick(DateTime.Now, default);
        await Task.WhenAll(s.Tick(Scheduler.Next(item, DateTime.Now).AddSeconds(1), default));
        Assert.Equal(["failed Дія за розкладом: причина"], seen);
    }
}
