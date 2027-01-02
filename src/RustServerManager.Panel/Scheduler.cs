using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RustServerManager.Panel;

/// <summary>Одна дія за розкладом. Час місцевий.</summary>
public record ScheduleItem
{
    public string Id { get; init; } = "";
    public string ServerId { get; init; } = "";
    /// <summary>restart, backup, wipe, update.</summary>
    public string Kind { get; init; } = "";
    /// <summary>Дні тижня, 0 = неділя. Порожньо: щодня.</summary>
    public int[] Days { get; init; } = [];
    public string Time { get; init; } = "05:00";
    public bool Enabled { get; init; } = true;
    /// <summary>Попередити гравців за 15, 5 і 1 хвилину.</summary>
    public bool Warn { get; init; }
    /// <summary>Текст попередження, {0}: скільки хвилин лишилося.</summary>
    public string Message { get; init; } = "";
    /// <summary>Власні налаштування дії.</summary>
    public JsonObject? Options { get; init; }
    public DateTime? LastRun { get; init; }
    /// <summary>Цей запуск пропустити.</summary>
    public DateTime? Skip { get; init; }
}

public delegate Task ScheduledAction(ServerInstance server, JsonObject? options, CancellationToken ct);

/// <summary>Запускає дії за розкладом. Можливості реєструють свою дію через Handle.</summary>
public sealed class Scheduler : BackgroundService
{
    static readonly int[] WarnMinutes = [15, 5, 1];
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    static readonly TimeSpan Late = TimeSpan.FromMinutes(5);

    readonly ServerManager _servers;
    readonly ILogger<Scheduler> _logger;
    readonly string _path;
    readonly Lock _lock = new();
    readonly Dictionary<string, ScheduledAction> _actions = [];
    readonly Dictionary<string, Func<ServerInstance, JsonObject?, DateTime, bool>> _runs = [];
    readonly Dictionary<string, (DateTime Next, HashSet<int> Warned)> _plan = [];
    List<ScheduleItem> _items;

    public Scheduler(ConfigStore store, ServerManager servers, ILogger<Scheduler> logger)
    {
        (_servers, _logger, _path) = (servers, logger, Path.Combine(store.Root, "schedules.json"));
        _items = File.Exists(_path) ? JsonSerializer.Deserialize<List<ScheduleItem>>(File.ReadAllText(_path)) ?? [] : [];
        Handle("restart", async (server, _, _) => { if (server.State == ServerState.Running) await server.RestartAsync(); });
    }

    /// <param name="runs">Чи виконується дія цього дня за своїми налаштуваннями. Кидає PanelException, якщо налаштування неправильні.</param>
    public void Handle(string kind, ScheduledAction action, Func<ServerInstance, JsonObject?, DateTime, bool>? runs = null)
    {
        lock (_lock)
        {
            _actions[kind] = action;
            if (runs is not null) _runs[kind] = runs;
        }
    }

    /// <summary>Найближчий запуск після вказаного часу.</summary>
    public static DateTime Next(ScheduleItem item, DateTime after)
    {
        var at = after.Date + TimeOnly.ParseExact(item.Time, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan();
        while (at <= after || (item.Days.Length > 0 && !item.Days.Contains((int)at.DayOfWeek))) at = at.AddDays(1);
        return at;
    }

    /// <summary>Те саме з урахуванням налаштувань дії. MaxValue: протягом року такого дня немає.</summary>
    DateTime NextRun(ScheduleItem item, DateTime after)
    {
        var at = Next(item, after);
        if (!_runs.TryGetValue(item.Kind, out var runs)) return at;
        var server = _servers.Get(item.ServerId);
        for (var end = after.AddYears(1); at < end; at = Next(item, at))
            if (runs(server, item.Options, at)) return at;
        return DateTime.MaxValue;
    }

    public object List(string serverId)
    {
        lock (_lock)
            return _items.Where(i => i.ServerId == serverId).OrderBy(i => i.Time)
                .Select(i => new { item = i, next = i.Enabled ? Plan(i, DateTime.Now).Next : (DateTime?)null }).ToList();
    }

    public ScheduleItem Save(string serverId, ScheduleItem item)
    {
        _servers.Get(serverId);
        if (!TimeOnly.TryParseExact(item.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw new PanelException("Вкажіть час.");
        if (item.Days is null || item.Days.Any(d => d is < 0 or > 6)) throw new PanelException("Виберіть дні тижня.");
        if (item.Message is null || item.Message.Length > 200) throw new PanelException("Повідомлення: не більше 200 символів.");
        lock (_lock)
        {
            if (!_actions.ContainsKey(item.Kind)) throw new PanelException("Невідома дія.");
            var old = _items.FirstOrDefault(i => i.Id == item.Id && i.ServerId == serverId);
            var next = item with
            {
                Id = old?.Id ?? Guid.NewGuid().ToString("n")[..8], ServerId = serverId, Days = [.. item.Days.Distinct().Order()],
                LastRun = old?.LastRun, Skip = null
            };
            if (NextRun(next, DateTime.Now) == DateTime.MaxValue) throw new PanelException("За таким розкладом дія ніколи не виконається. Перевірте дні тижня.");
            Store([.. _items.Where(i => i.Id != next.Id), next]);
            _plan.Remove(next.Id);
            return next;
        }
    }

    public void Delete(string serverId, string id)
    {
        lock (_lock)
        {
            Store([.. _items.Where(i => i.Id != id || i.ServerId != serverId)]);
            _plan.Remove(id);
        }
    }

    /// <summary>Пропускає найближчий запуск або скасовує пропуск.</summary>
    public void ToggleSkip(string serverId, string id)
    {
        lock (_lock)
        {
            var item = _items.FirstOrDefault(i => i.Id == id && i.ServerId == serverId) ?? throw new PanelException("Такого розкладу немає.");
            var next = Plan(item, DateTime.Now).Next;
            Replace(item with { Skip = item.Skip == next ? null : next });
        }
    }

    void Replace(ScheduleItem item) => Store([.. _items.Select(i => i.Id == item.Id ? item : i)]);

    void Store(List<ScheduleItem> items)
    {
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(items, Json));
        File.Move(_path + ".tmp", _path, true);
        _items = items;
    }

    (DateTime Next, HashSet<int> Warned) Plan(ScheduleItem item, DateTime now)
    {
        if (_plan.TryGetValue(item.Id, out var plan)) return plan;
        var next = NextRun(item, now);
        // Розклад могли створити за три хвилини до запуску: про 15 і 5 хвилин уже не пишемо.
        return _plan[item.Id] = (next, [.. WarnMinutes.Where(m => next.AddMinutes(-m) < now)]);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                try { Tick(DateTime.Now, stop); }
                catch (Exception e) when (e is not OperationCanceledException) { _logger.LogError(e, "Schedule"); }
                await Task.Delay(1000, stop);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Повертає запущені дії (для тестів).</summary>
    public List<Task> Tick(DateTime now, CancellationToken ct)
    {
        var started = new List<Task>();
        lock (_lock)
            foreach (var item in _items.Where(i => i.Enabled).ToList())
            {
                if (_servers.All.FirstOrDefault(s => s.Config.Id == item.ServerId) is not { } server) continue;
                var (next, warned) = Plan(item, now);
                var skip = item.Skip == next;
                if (now < next)
                {
                    var due = WarnMinutes.Where(m => now >= next.AddMinutes(-m) && !warned.Contains(m)).ToList();
                    if (due.Count == 0) continue;
                    warned.UnionWith(due);
                    if (item.Warn && !skip && server.State == ServerState.Running) started.Add(WarnAsync(server, item, due.Min()));
                    continue;
                }
                _plan.Remove(item.Id);
                // ПК спав або панель була закрита: пропущене не наздоганяємо.
                if (skip || now - next > Late) { if (item.Skip is not null) Replace(item with { Skip = null }); continue; }
                Replace(item with { LastRun = now, Skip = null });
                if (_actions.TryGetValue(item.Kind, out var action)) started.Add(RunAsync(server, item, action, ct));
            }
        return started;
    }

    static async Task WarnAsync(ServerInstance server, ScheduleItem item, int minutes)
    {
        var text = item.Message.Trim() is { Length: > 0 } m ? m : "Server restart in {0} min.";
        try { await server.SayAsync(text.Replace("{0}", $"{minutes}")); }
        catch (Exception e) { server.Log.Add("error", e.Message); }
    }

    static async Task RunAsync(ServerInstance server, ScheduleItem item, ScheduledAction action, CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            server.Log.Add("panel", "Виконується дія за розкладом.");
            await action(server, item.Options, ct);
        }
        catch (Exception e)
        {
            server.Log.Add("error", $"Дія за розкладом: {e.Message}");
            server.Raise("failed", $"Дія за розкладом: {e.Message}");
        }
    }
}

public static class ScheduleFeature
{
    public static RouteGroupBuilder MapSchedules(this RouteGroupBuilder api)
    {
        api.MapGet("/servers/{id}/schedule", (string id, Scheduler s) => s.List(id));
        api.MapPut("/servers/{id}/schedule", (string id, ScheduleItem item, Scheduler s) => s.Save(id, item));
        api.MapDelete("/servers/{id}/schedule/{item}", (string id, string item, Scheduler s) => s.Delete(id, item));
        api.MapPost("/servers/{id}/schedule/{item}/skip", (string id, string item, Scheduler s) => s.ToggleSkip(id, item));
        return api;
    }
}
