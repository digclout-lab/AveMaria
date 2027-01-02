using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <summary>Підібрана карта. Без розміру: лишається той, що в налаштуваннях.</summary>
public record SeedChoice(int Seed, int? Size = null);

public record WipeOptions
{
    /// <summary>Разом із картою стерти вивчені креслення.</summary>
    public bool Blueprints { get; init; }
    /// <summary>random, value, same, queue.</summary>
    public string Seed { get; init; } = "random";
    public int? Value { get; init; }
    public int? Size { get; init; }
    public bool Backup { get; init; } = true;
    /// <summary>Дані плагінів і модів, які теж стерти. Шляхи від теки сервера.</summary>
    public string[] Data { get; init; } = [];
    /// <summary>Для розкладу: лише перший четвер місяця, день оновлення Rust.</summary>
    public bool FirstThursday { get; init; }
}

public record WipeRequest(string Name, WipeOptions Options, int WarnMinutes = 0, string Message = "");
public record WipeFile(string Name, long Size);
/// <summary>Setup: це не прогрес гравців, а налаштування чи збережені будівлі.</summary>
public record WipeData(string Path, int Files, long Size, bool Setup);

/// <summary>Які файли гри стирає вайп. Перевірено на збірці з протоколом збереження 291.</summary>
public static partial class WipeFiles
{
    // Світ: збереження (у ньому ж команди й контакти гравців), навігація NPC, кеш згенерованої карти.
    // sv.files: картинки табличок і фото, привʼязані до номерів обʼєктів. У новому світі номери йдуть спочатку, і старі картинки дісталися б чужим обʼєктам.
    // player.deaths: історії життів у старому світі.
    //
    // Лишаються: player.states (заглушення чату, скарги й вигляд гравця; місії й туман гра скидає сама, коли змінився світ),
    // player.identities (імена за SteamID), player.tokens і companion.id (Rust+), clans (клани гра веде між вайпами),
    // relationship (лише лічильник номерів команд), sv.ugc_moderation (заборонені картинки), nexus, cfg з банами й адміністраторами.
    // Завантажена за посиланням карта (назва_хеш.map) теж лишається: вона не змінюється, і качати її вдруге нема потреби.
    [GeneratedRegex(@"\.(sav|navmesh)(\..+)?$|^[a-z]+\.\d+\.\d+\.\d+\.map$|_(occlusion|oceanpatrol)(_\d+)?\.dat$|^(sv\.files|player\.deaths)\.(.+\.)?db(-wal|-shm|-journal)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Map();

    [GeneratedRegex(@"^player\.blueprints\.(.+\.)?db(-wal|-shm|-journal)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Blueprints();

    // Не прогрес гравців, а те, що налаштував власник: набори, товари, магазини, бази для рейдів.
    [GeneratedRegex(@"/(kits_data|products|npc_stores|sell_prices|npc_data|reward_data|GUIShopButtonSettings|BetterChat|CustomNpcs)\.json$|/(copypaste|SpawnsDatabase|RaidableBases)(/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Setup();

    static string Root(string dir) => Path.Combine(dir, "server", ServerInstance.Identity);

    public static List<FileInfo> World(string dir) => Find(dir, Map());
    public static List<FileInfo> Learned(string dir) => Find(dir, Blueprints());

    static List<FileInfo> Find(string dir, Regex names) => Directory.Exists(Root(dir))
        ? [.. new DirectoryInfo(Root(dir)).EnumerateFiles().Where(f => names.IsMatch(f.Name)).OrderBy(f => f.Name)] : [];

    const int FolderLimit = 30;

    /// <summary>Дані плагінів uMod і Harmony-модів. Теку, де дуже багато файлів (по одному на гравця), показуємо одним рядком.</summary>
    public static List<WipeData> Data(string dir)
    {
        var result = new List<WipeData>();
        Add(new DirectoryInfo(Path.Combine(dir, "oxide", "data")));
        var harmony = new DirectoryInfo(Path.Combine(dir, "HarmonyConfig"));
        if (harmony.Exists)
            foreach (var mod in harmony.EnumerateDirectories())
            {
                Add(new DirectoryInfo(Path.Combine(mod.FullName, "data")));
                foreach (var f in mod.EnumerateFiles().Where(f => Allowed(Relative(dir, f.FullName)))) Row(f.FullName, 1, f.Length);
            }
        return [.. result.OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase)];

        void Add(DirectoryInfo folder)
        {
            if (!folder.Exists) return;
            foreach (var f in folder.EnumerateFiles().Where(f => Allowed(Relative(dir, f.FullName)))) Row(f.FullName, 1, f.Length);
            foreach (var sub in folder.EnumerateDirectories())
            {
                var files = sub.EnumerateFiles("*", SearchOption.AllDirectories).ToList();
                if (files.Count > FolderLimit) Row(sub.FullName, files.Count, files.Sum(f => f.Length));
                else Add(sub);
            }
        }

        void Row(string path, int files, long size)
        {
            var name = Relative(dir, path);
            result.Add(new(name, files, size, Setup().IsMatch(name)));
        }
    }

    static string Relative(string dir, string path) => Path.GetRelativePath(dir, path).Replace('\\', '/');

    /// <summary>Повний шлях до даних плагіна. Налаштування, права та все поза теками даних стерти не можна.</summary>
    public static string DataPath(string dir, string name)
    {
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(dir, name))); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { full = ""; }
        return full != "" && Allowed(Relative(dir, full)) ? full : throw new PanelException("Серед даних плагінів є файл, який не можна стерти. Оновіть сторінку й виберіть ще раз.");
    }

    static bool Allowed(string name) => name.Split('/') switch
    {
        // oxide.users.data, oxide.groups.data: права гравців, вони не від вайпу залежать.
        [var a, var b, var file, ..] when Same(a, "oxide") && Same(b, "data") => !file.StartsWith("oxide.", StringComparison.OrdinalIgnoreCase),
        [var a, _, var b, _, ..] when Same(a, "HarmonyConfig") && Same(b, "data") => true,
        [var a, var mod, var file] when Same(a, "HarmonyConfig") && Same(mod, "Kits") => Same(file, "player_data.json") || Same(file, "kits_data.json"),
        _ => false
    };

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Прибирає всі файли або жодного: спершу переносить їх у тимчасову теку на тому самому диску, потім викликає commit і лише тоді видаляє.
    /// Повертає теку, яку не вдалося видалити до кінця, або null.
    /// </summary>
    public static async Task<string?> RemoveAsync(string dir, IEnumerable<string> paths, Action commit, int attempts = 10)
    {
        var trash = Path.Combine(dir, ".wipe-" + Guid.NewGuid().ToString("n")[..8]);
        var moved = new List<(string From, string To)>();
        try
        {
            Directory.CreateDirectory(trash);
            foreach (var path in paths)
            {
                var to = Path.Combine(trash, $"{moved.Count}-{Path.GetFileName(path)}");
                if (await MoveAsync(path, to, attempts)) moved.Add((path, to));
            }
            commit();
        }
        catch (Exception e)
        {
            var lost = false;
            foreach (var (from, to) in Enumerable.Reverse(moved))
                try { await MoveAsync(to, from, attempts); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { lost = true; }
            if (lost) throw new PanelException($"Вайп не вдався, і частину файлів не вдалося повернути. Вони в теці {trash}. {e.Message}");
            try { Directory.Delete(trash, true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            if (e is IOException or UnauthorizedAccessException) throw new PanelException($"Файл зайнятий іншою програмою, тому нічого не стерто. {e.Message}");
            throw;
        }
        try { Directory.Delete(trash, true); return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return trash; }
    }

    /// <summary>Одразу після зупинки файл ще може тримати антивірус, тому пробуємо кілька разів.</summary>
    static async Task<bool> MoveAsync(string from, string to, int attempts)
    {
        for (var i = 1; ; i++)
            try
            {
                if (File.Exists(from)) File.Move(from, to);
                else if (Directory.Exists(from)) Directory.Move(from, to);
                else return false;
                return true;
            }
            catch (Exception e) when (i < attempts && e is IOException or UnauthorizedAccessException) { await Task.Delay(300); }
    }
}

public sealed class WipeService(ConfigStore store, ServerManager servers, BackupService backups)
{
    sealed class Job
    {
        public string Stage = "";
        public DateTime? Until;
        public readonly CancellationTokenSource Cancel = new();
    }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    static readonly int[] WarnMinutes = [15, 5, 1];

    readonly string _path = Path.Combine(store.Root, "wipes.json");
    readonly Lock _lock = new();
    readonly ConcurrentDictionary<string, Job> _jobs = new();
    readonly ConcurrentDictionary<string, string> _errors = new(); // чому не вдався останній ручний вайп

    /// <summary>Хвилина попередження (коротша в тестах).</summary>
    public TimeSpan Minute { get; init; } = TimeSpan.FromMinutes(1);

    // ---- Черга seed ----

    Dictionary<string, List<SeedChoice>> Load() =>
        File.Exists(_path) ? JsonSerializer.Deserialize<Dictionary<string, List<SeedChoice>>>(File.ReadAllText(_path), Json) ?? [] : [];

    public List<SeedChoice> Queue(string id) { lock (_lock) return Load().GetValueOrDefault(id) ?? []; }

    public List<SeedChoice> SetQueue(string id, List<SeedChoice> queue)
    {
        servers.Get(id);
        if (queue.Count > 100) throw new PanelException("У черзі може бути до 100 карт.");
        foreach (var s in queue) CheckMap(s.Seed, s.Size);
        lock (_lock)
        {
            var all = Load();
            all[id] = queue;
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(all, Json));
            File.Move(_path + ".tmp", _path, true);
        }
        return queue;
    }

    static void CheckMap(int? seed, int? size)
    {
        if (seed is < 0) throw new PanelException($"Seed: допустимо від 0 до {int.MaxValue}.");
        if (size is < 1000 or > 6000) throw new PanelException("Розмір карти: допустимо від 1000 до 6000.");
    }

    // ---- Налаштування вайпу ----

    static WipeOptions Check(ServerInstance server, WipeOptions o)
    {
        if (o.Seed is not ("random" or "value" or "same" or "queue")) throw new PanelException("Виберіть, яка карта буде після вайпу.");
        if (o.Seed == "value" && o.Value is null) throw new PanelException("Вкажіть seed.");
        CheckMap(o.Value, o.Size);
        foreach (var d in o.Data ?? []) WipeFiles.DataPath(server.Dir, d);
        return o with { Data = o.Data ?? [] };
    }

    static WipeOptions Read(JsonObject? options)
    {
        try { return options.Deserialize<WipeOptions>(Json) ?? new(); }
        catch (JsonException) { throw new PanelException("Перевірте, чи всі поля заповнено правильно."); }
    }

    /// <summary>Чи виконується вайп за розкладом цього дня.</summary>
    public static bool Runs(ServerInstance server, JsonObject? options, DateTime at) =>
        !Check(server, Read(options)).FirstThursday || at is { DayOfWeek: DayOfWeek.Thursday, Day: <= 7 };

    public Task RunScheduledAsync(ServerInstance server, JsonObject? options, CancellationToken ct) => RunAsync(server, Check(server, Read(options)), 0, "", ct);

    // ---- Вайп ----

    public object Status(string id)
    {
        var dir = servers.Get(id).Dir;
        _jobs.TryGetValue(id, out var job);
        return new
        {
            stage = job?.Stage, until = job?.Until, error = job is null ? _errors.GetValueOrDefault(id) : null, queue = Queue(id), data = WipeFiles.Data(dir),
            map = WipeFiles.World(dir).Select(f => new WipeFile(f.Name, f.Length)), blueprints = WipeFiles.Learned(dir).Select(f => new WipeFile(f.Name, f.Length))
        };
    }

    /// <summary>Ручний вайп. Перевіряє все одразу, а працює у фоні.</summary>
    public void Start(string id, WipeRequest request)
    {
        var server = servers.Get(id);
        if (request.Name != server.Config.Settings.Name) throw new PanelException("Назва не збігається.");
        if (server.State is ServerState.NotInstalled) throw new PanelException("Спершу встановіть сервер.");
        if (server.State is ServerState.Installing or ServerState.Stopping) throw new PanelException("Зачекайте, доки завершиться поточна дія.");
        if (request.WarnMinutes is < 0 or > 60) throw new PanelException("Попередити можна не раніше ніж за 60 хвилин.");
        if (request.Message is null || request.Message.Length > 200) throw new PanelException("Повідомлення: не більше 200 символів.");
        var options = Check(server, request.Options ?? new());
        var run = RunAsync(server, options, request.WarnMinutes, request.Message, CancellationToken.None);
        if (run.IsFaulted) run.GetAwaiter().GetResult(); // вайп уже триває
        _errors.TryRemove(id, out string? _);
        _ = Report();

        async Task Report()
        {
            try { await run; }
            catch (OperationCanceledException) { server.Log.Add("panel", "Вайп скасовано."); }
            catch (Exception e)
            {
                _errors[id] = $"Вайп не виконано: {e.Message}";
                server.Log.Add("error", $"Вайп не виконано: {e.Message}");
                server.Raise("failed", $"Вайп не виконано: {e.Message}");
            }
        }
    }

    /// <summary>Скасувати можна, доки гравців попереджають. Далі сервер уже зупинено.</summary>
    public void Cancel(string id)
    {
        if (!_jobs.TryGetValue(id, out var job) || job.Until is null) throw new PanelException("Вайп уже не скасувати.");
        job.Cancel.Cancel();
    }

    public async Task RunAsync(ServerInstance server, WipeOptions o, int warnMinutes, string message, CancellationToken ct)
    {
        var id = server.Config.Id;
        var job = new Job();
        if (!_jobs.TryAdd(id, job)) throw new PanelException("Вайп уже триває.");
        try
        {
            if (warnMinutes > 0 && server.State == ServerState.Running) await WarnAsync(server, job, warnMinutes, message, ct);

            // Після збою сервер стоїть і чекає автоперезапуску: для людини він теж «працює».
            var live = server.State is ServerState.Starting or ServerState.Running || server.RestartPending;
            if (live)
            {
                job.Stage = "Зупинка сервера";
                await server.StopAsync();
            }
            try { await server.WhileStoppedAsync("Вайп", stop => WipeAsync(server, o, job, stop)); }
            finally
            {
                if (live && server.State == ServerState.Stopped)
                    try { server.Start(); }
                    catch (PanelException e)
                    {
                        server.Log.Add("error", $"Сервер не запущено: {e.Message}");
                        server.Raise("failed", $"Сервер не запущено: {e.Message}");
                    }
            }
        }
        finally { _jobs.TryRemove(id, out _); }
    }

    async Task WarnAsync(ServerInstance server, Job job, int minutes, string message, CancellationToken ct)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, job.Cancel.Token);
        var text = message.Trim() is { Length: > 0 } m ? m : "Wipe in {0} min.";
        job.Stage = "Гравців попереджено";
        job.Until = DateTime.UtcNow + Minute * minutes;
        for (var left = minutes; left > 0; left--)
        {
            if (server.State != ServerState.Running) break; // попереджати вже нікого
            if (left == minutes || WarnMinutes.Contains(left))
                try { await server.SayAsync(text.Replace("{0}", $"{left}")); }
                catch (PanelException e) { server.Log.Add("error", e.Message); }
            await Task.Delay(Minute, both.Token);
        }
        job.Until = null;
        both.Token.ThrowIfCancellationRequested();
    }

    async Task WipeAsync(ServerInstance server, WipeOptions o, Job job, CancellationToken ct)
    {
        void Stage(string text) { job.Stage = text; server.SetActivity(text); }
        var id = server.Config.Id;
        if (o.Backup)
        {
            Stage("Копія перед вайпом");
            try { await backups.CreateAsync(server, "wipe", ct); }
            catch (Exception e) when (e is not OperationCanceledException) { throw new PanelException($"Копія не вдалася, тому нічого не стерто. {e.Message}"); }
        }
        ct.ThrowIfCancellationRequested();

        Stage("Вайп");
        var settings = server.Config.Settings;
        var next = o.Seed == "queue" && settings.LevelUrl == "" ? Queue(id).FirstOrDefault() : null;
        if (settings.LevelUrl == "") // власну карту seed не змінює
            settings = settings with
            {
                Seed = o.Seed switch { "same" => settings.Seed, "value" => o.Value!.Value, _ => next?.Seed ?? RandomNumberGenerator.GetInt32(1, int.MaxValue) },
                WorldSize = next?.Size ?? o.Size ?? settings.WorldSize
            };
        var files = WipeFiles.World(server.Dir).Concat(o.Blueprints ? WipeFiles.Learned(server.Dir) : []).Select(f => f.FullName)
            .Concat(o.Data.Select(d => WipeFiles.DataPath(server.Dir, d))).ToList();
        var left = await WipeFiles.RemoveAsync(server.Dir, files, () => servers.Update(id, settings));
        if (left is not null) server.Log.Add("error", $"Вайп зроблено, але старі файли не вдалося видалити до кінця. Видаліть теку {left}.");
        if (next is not null) SetQueue(id, [.. Queue(id).Skip(1)]);

        var text = $"{(o.Blueprints ? "Вайп карти з кресленнями" : "Вайп карти")}. Seed {settings.Seed}, розмір {settings.WorldSize}.";
        server.Log.Add("panel", text);
        server.Raise("wiped", text);
    }
}

/// <summary>Вайпи карти й креслень.</summary>
public static class WipesFeature
{
    public static IServiceCollection AddWipes(this IServiceCollection services) => services.AddSingleton<WipeService>();

    public static RouteGroupBuilder MapWipes(this RouteGroupBuilder api)
    {
        var services = ((IEndpointRouteBuilder)api).ServiceProvider;
        var wipes = services.GetRequiredService<WipeService>();
        services.GetRequiredService<Scheduler>().Handle("wipe", wipes.RunScheduledAsync, WipeService.Runs);

        api.MapGet("/servers/{id}/wipe", (string id) => wipes.Status(id));
        api.MapPost("/servers/{id}/wipe", (string id, WipeRequest r) => wipes.Start(id, r));
        api.MapPost("/servers/{id}/wipe/cancel", (string id) => wipes.Cancel(id));
        api.MapPut("/servers/{id}/wipe/queue", (string id, List<SeedChoice> queue) => wipes.SetQueue(id, queue));
        return api;
    }
}
