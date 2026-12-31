using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AveMaria.Panel;

/// <param name="Backup">Зробити копію перед оновленням.</param>
/// <param name="Minutes">За скільки хвилин попередити гравців. 0: одразу.</param>
/// <param name="Oxide">Оновлювати uMod і тоді, коли нової версії Rust немає.</param>
/// <param name="WaitHours">Скільки годин після виходу Rust чекати на новий uMod.</param>
/// <param name="Message">Текст у чаті, {0}: скільки хвилин лишилося.</param>
public record UpdateOptions(bool Backup = true, int Minutes = 15, bool Oxide = true, int WaitHours = 24, string? Message = null)
{
    public static UpdateOptions Read(JsonObject? json)
    {
        try { return (json?.Deserialize<UpdateOptions>(JsonSerializerOptions.Web) ?? new()).Check(); }
        catch (JsonException) { throw new PanelException("Перевірте налаштування оновлення."); }
    }

    public UpdateOptions Check() => Minutes is >= 0 and <= 60 && WaitHours is >= 0 and <= 168 && (Message?.Length ?? 0) <= 200
        ? this : throw new PanelException("Перевірте налаштування оновлення.");
}

/// <summary>Перевіряє нові версії Rust і uMod та оновлює сервер: попередження, зупинка, копія, встановлення, запуск.</summary>
public sealed partial class AutoUpdateService(SteamCmd steam, OxideService oxide, BackupService backups)
{
    sealed class Job { public DateTime? At; public readonly CancellationTokenSource Cts = new(); }
    record Versions(RustBuild Rust, string? Oxide, DateTime OxidePublished, DateTime CheckedAt);
    record Plan(bool Rust);

    /// <summary>uMod часто викладають за кілька хвилин до того, як Steam відкриє нову версію Rust усім.</summary>
    static readonly TimeSpan OxideEarly = TimeSpan.FromHours(1);

    readonly ConcurrentDictionary<string, Job> _jobs = new();
    readonly SemaphoreSlim _checking = new(1, 1);
    Versions? _latest;

    /// <summary>Хвилина відліку (коротша в тестах).</summary>
    public TimeSpan Minute { get; init; } = TimeSpan.FromMinutes(1);
    public Func<string, long> FreeBytes { get; init; } = dir => new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace;

    public object View(ServerInstance server)
    {
        var (v, build, mod) = (_latest, SteamCmd.InstalledBuild(server.Dir), server.Config.OxideVersion);
        _jobs.TryGetValue(server.Config.Id, out var job);
        return new
        {
            checkedAt = v?.CheckedAt, updating = job is not null, startsAt = job?.At,
            rust = new { installed = build, latest = v?.Rust.Id, released = v?.Rust.Released, fresh = v is not null && v.Rust.Id != build },
            oxide = mod is null ? null : new { installed = mod, latest = v?.Oxide, released = v?.Oxide is null ? (DateTime?)null : v.OxidePublished, fresh = v?.Oxide is { } o && o != mod }
        };
    }

    public async Task CheckAsync(TimeSpan wait, CancellationToken ct)
    {
        var asked = DateTime.UtcNow;
        if (!await _checking.WaitAsync(wait, ct)) throw new PanelException("Перевірка вже триває. Спробуйте за хвилину.");
        try
        {
            if (_latest?.CheckedAt > asked) return; // щойно перевірив інший сервер
            var rust = await steam.LatestAsync(wait, ct);
            try
            {
                var mod = await oxide.LatestAsync(ct);
                _latest = new(rust, mod.Version, mod.Published.ToUniversalTime(), DateTime.UtcNow);
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                _latest = new(rust, null, default, DateTime.UtcNow);
            }
        }
        finally { _checking.Release(); }
    }

    /// <summary>Кнопка «Оновити». Повертається, коли відлік почався, решта йде у фоні.</summary>
    public async Task StartAsync(ServerInstance server, UpdateOptions options, CancellationToken ct)
    {
        var job = Enter(server);
        Plan plan;
        try { plan = await PlanAsync(server, options.Check(), false, ct) ?? throw new PanelException("Оновлень немає, на сервері остання версія."); }
        catch { _jobs.TryRemove(server.Config.Id, out _); throw; }
        Background = Task.Run(async () =>
        {
            try { await RunAsync(server, options, plan, job, default); }
            catch (Exception e)
            {
                server.Log.Add("error", $"Оновлення: {e.Message}");
                server.Raise("failed", $"Оновлення: {e.Message}");
            }
        }, CancellationToken.None);
    }

    /// <summary>Останнє оновлення, запущене кнопкою (для тестів).</summary>
    public Task Background { get; private set; } = Task.CompletedTask;

    public async Task RunScheduledAsync(ServerInstance server, UpdateOptions options, CancellationToken ct)
    {
        var job = Enter(server);
        Plan? plan;
        try { plan = await PlanAsync(server, options, true, ct); }
        catch { _jobs.TryRemove(server.Config.Id, out _); throw; }
        if (plan is null) _jobs.TryRemove(server.Config.Id, out _);
        else await RunAsync(server, options, plan, job, ct);
    }

    public async Task CancelAsync(ServerInstance server, string? message)
    {
        if (!_jobs.TryGetValue(server.Config.Id, out var job) || job.At is null) throw new PanelException("Відлік уже закінчився, оновлення почалося.");
        job.Cts.Cancel();
        if (server.State != ServerState.Running || string.IsNullOrWhiteSpace(message) || message.Length > 200) return;
        try { await server.SayAsync(message); }
        catch (PanelException e) { server.Log.Add("error", e.Message); }
    }

    Job Enter(ServerInstance server)
    {
        var job = new Job();
        return _jobs.TryAdd(server.Config.Id, job) ? job : throw new PanelException("Оновлення цього сервера вже триває.");
    }

    /// <summary>Вирішує, чи є що оновлювати. null: нічого не робити. Гравців тут ще не турбуємо.</summary>
    async Task<Plan?> PlanAsync(ServerInstance server, UpdateOptions options, bool scheduled, CancellationToken ct)
    {
        RequireIdle(server);
        await CheckAsync(scheduled ? TimeSpan.FromHours(1) : TimeSpan.FromSeconds(10), ct);
        var v = _latest!;
        var mod = server.Config.OxideVersion;
        // Rust без свіжого uMod лишив би сервер без плагінів, тож без звʼязку з GitHub навіть не починаємо.
        if (mod is not null && v.Oxide is null) throw new PanelException("Не вдалося дізнатися останню версію uMod, тому сервер не оновлено. Перевірте інтернет і спробуйте ще раз.");
        var rust = v.Rust.Id != SteamCmd.InstalledBuild(server.Dir);
        var oxideNew = options.Oxide && mod is not null && v.Oxide != mod;

        if (scheduled && rust && mod is not null && v.OxidePublished < v.Rust.Released - OxideEarly && DateTime.UtcNow < v.Rust.Released.AddHours(options.WaitHours))
        {
            server.Log.Add("panel", "Вийшла нова версія Rust, але новий uMod ще не вийшов. Оновлення відкладено до наступного разу за розкладом.");
            return null;
        }
        // Щойно викладений uMod може бути для версії Rust, яку Steam відкриє за кілька хвилин.
        if (scheduled && !rust && oxideNew && DateTime.UtcNow < v.OxidePublished + OxideEarly)
        {
            server.Log.Add("panel", "Новий uMod вийшов менш ніж годину тому. Оновлення відкладено до наступного разу за розкладом.");
            return null;
        }
        if (!rust && !oxideNew)
        {
            if (scheduled) server.Log.Add("panel", "Оновлень немає.");
            return null;
        }
        if (rust) CheckDisk(server);
        return new(rust);
    }

    static void RequireIdle(ServerInstance server)
    {
        if (server.State == ServerState.NotInstalled) throw new PanelException("Спершу встановіть сервер.");
        if (server.State is ServerState.Installing or ServerState.Stopping) throw new PanelException("Зачекайте, доки завершиться поточна дія.");
    }

    void CheckDisk(ServerInstance server)
    {
        // Скільки завантажить Steam, наперед невідомо. Найгірший випадок: усі файли гри наново.
        var need = (SteamCmd.InstalledSize(server.Dir) ?? 6L << 30) + (1L << 30);
        long free;
        try { free = FreeBytes(server.Dir); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return; }
        if (free < need) throw new PanelException($"На диску замало місця для оновлення. Вільно {free >> 30} ГБ, потрібно {(need >> 30) + 1} ГБ.");
    }

    async Task RunAsync(ServerInstance server, UpdateOptions options, Plan plan, Job job, CancellationToken ct)
    {
        long started;
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, job.Cts.Token);
            try { await CountdownAsync(server, options, job, stop.Token); }
            catch (OperationCanceledException)
            {
                server.Log.Add("panel", "Оновлення скасовано.");
                return;
            }
            started = await UpdateAsync(server, options, plan);
        }
        finally { _jobs.TryRemove(server.Config.Id, out _); }
        if (started > 0) await WatchHarmonyAsync(server, started, ct);
    }

    async Task CountdownAsync(ServerInstance server, UpdateOptions options, Job job, CancellationToken ct)
    {
        var marks = new Queue<int>(new[] { options.Minutes, 5, 1 }.Where(m => m > 0 && m <= options.Minutes).Distinct());
        var at = DateTime.UtcNow + options.Minutes * Minute;
        if (options.Minutes > 0) job.At = at;
        // Сервер зупинили або він упав: попереджати вже нікого.
        while (server.State == ServerState.Running && at - DateTime.UtcNow is var left && left > TimeSpan.Zero)
        {
            if (marks.TryPeek(out var mark) && left <= mark * Minute)
            {
                marks.Dequeue();
                var text = options.Message?.Trim() is { Length: > 0 } m ? m : "Server update in {0} min.";
                try { await server.SayAsync(text.Replace("{0}", $"{mark}")); }
                catch (PanelException e) { server.Log.Add("error", e.Message); }
                continue;
            }
            var pause = left - mark * Minute; // до наступного попередження або до кінця
            await Task.Delay(pause < TimeSpan.FromSeconds(1) ? pause : TimeSpan.FromSeconds(1), ct);
        }
        job.At = null; // відтепер скасувати відлік не можна
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>Повертає номер рядка консолі, після якого сервер запущено знову, або 0, якщо він не працював.</summary>
    async Task<long> UpdateAsync(ServerInstance server, UpdateOptions options, Plan plan)
    {
        RequireIdle(server);
        var wasOn = server.State is ServerState.Starting or ServerState.Running || server.RestartPending;
        var (build, mod) = (SteamCmd.InstalledBuild(server.Dir), server.Config.OxideVersion);
        if (wasOn) await server.StopAsync();

        var changing = false;
        try
        {
            if (options.Backup)
                try { await server.WhileStoppedAsync("Копія перед оновленням", ct => backups.CreateAsync(server, "перед оновленням", ct)); }
                catch (Exception e) when (e is not OperationCanceledException) { throw new PanelException($"Сервер не оновлено, бо не вдалося зробити копію. Причина: {e.Message}"); }
            changing = true;
            await (plan.Rust ? server.InstallAsync() : server.InstallOxideAsync());
        }
        catch (Exception e)
        {
            // Пошкоджений сервер не запускаємо. Нічого не встигло змінитися: повертаємо гравцям стару версію.
            var intact = !changing || e is PanelException and not BrokenInstallException || !plan.Rust && e is HttpRequestException;
            if (wasOn && intact)
                try { StartAgain(server); }
                catch (PanelException start) { server.Log.Add("error", $"Перезапуск не вдався: {start.Message}"); }
            else if (wasOn) server.Log.Add("error", "Сервер лишається зупиненим.");
            if (e is OperationCanceledException) return 0; // скасувала людина, про це вже є запис
            throw;
        }

        var (nextBuild, nextMod) = (SteamCmd.InstalledBuild(server.Dir), server.Config.OxideVersion);
        if (nextBuild != build && nextMod != mod) server.Raise("updated", $"Rust оновлено до збірки {nextBuild}, а uMod до версії {nextMod}.");
        else if (nextBuild != build) server.Raise("updated", $"Rust оновлено до збірки {nextBuild}.");
        else if (nextMod != mod) server.Raise("updated", $"uMod оновлено до версії {nextMod}.");
        else server.Log.Add("panel", "Версія після оновлення не змінилася.");
        return wasOn ? StartAgain(server) : 0;
    }

    static long StartAgain(ServerInstance server)
    {
        var last = server.Log.Snapshot().LastOrDefault()?.Seq ?? 0;
        if (server.State == ServerState.Stopped) server.Start(); // інакше його вже запустила людина
        return last;
    }

    /// <summary>Чекає, доки сервер завантажиться, і каже, які Harmony-моди не підійшли до нової версії гри.</summary>
    async Task WatchHarmonyAsync(ServerInstance server, long after, CancellationToken ct)
    {
        var broken = new SortedSet<string>();
        try
        {
            for (var (i, last) = (0, false); i < 3600 && !last; i++)
            {
                last = server.State != ServerState.Starting;
                await Task.Delay(1000, ct); // після готовності ще раз: журнал читається із затримкою
                foreach (var line in server.Log.Snapshot().Where(l => l.Seq > after))
                {
                    after = line.Seq;
                    if (FailedMod().Match(line.Text) is { Success: true } m) broken.Add(m.Groups[1].Value.Replace("com.facepunch.rust_dedicated.", ""));
                }
            }
        }
        catch (OperationCanceledException) { return; }
        if (broken.Count == 0) return;
        var text = $"Після оновлення не працюють Harmony-моди {string.Join(", ", broken)}. Оновіть або вимкніть їх на вкладці «Моди».";
        server.Log.Add("error", text);
        server.Raise("failed", text);
    }

    [GeneratedRegex(@"\[HarmonyLoader ([^\]]+)\] Failed to (?:patch|load)")] private static partial Regex FailedMod();
}

/// <summary>Оновлення Rust і uMod за розкладом.</summary>
public static class AutoUpdateFeature
{
    public static IServiceCollection AddAutoUpdate(this IServiceCollection services) => services.AddSingleton<AutoUpdateService>();

    public static RouteGroupBuilder MapAutoUpdate(this RouteGroupBuilder api)
    {
        var services = ((IEndpointRouteBuilder)api).ServiceProvider;
        var updates = services.GetRequiredService<AutoUpdateService>();
        services.GetRequiredService<Scheduler>().Handle("update", (server, options, ct) => updates.RunScheduledAsync(server, UpdateOptions.Read(options), ct));

        api.MapGet("/servers/{id}/autoupdate", (string id, ServerManager servers) => updates.View(servers.Get(id)));
        api.MapPost("/servers/{id}/autoupdate/check", async (string id, ServerManager servers, CancellationToken ct) =>
        {
            var server = servers.Get(id);
            await updates.CheckAsync(TimeSpan.FromSeconds(10), ct);
            return updates.View(server);
        });
        api.MapPost("/servers/{id}/autoupdate/run", (string id, UpdateOptions options, ServerManager servers, CancellationToken ct) => updates.StartAsync(servers.Get(id), options, ct));
        api.MapPost("/servers/{id}/autoupdate/cancel", (string id, CancelUpdateBody b, ServerManager servers) => updates.CancelAsync(servers.Get(id), b.Message));
        return api;
    }
}

record CancelUpdateBody(string? Message);
