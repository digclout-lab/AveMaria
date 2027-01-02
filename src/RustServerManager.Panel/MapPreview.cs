using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <summary>Картинка карти за seed і розміром.</summary>
public static class MapPreviewFeature
{
    public static IServiceCollection AddMapPreview(this IServiceCollection services) => services.AddSingleton<MapRenderService>();

    public static RouteGroupBuilder MapMapPreview(this RouteGroupBuilder api)
    {
        // Створити одразу: прибирає те, що лишилося після аварійного завершення панелі.
        ((IEndpointRouteBuilder)api).ServiceProvider.GetRequiredService<MapRenderService>();
        api.MapGet("/servers/{id}/map-preview", (string id, ServerManager servers, MapRenderService maps) => maps.View(servers.Get(id)));
        api.MapPost("/servers/{id}/map-preview", (string id, MapRequest b, ServerManager servers, MapRenderService maps) =>
        {
            var server = servers.Get(id);
            if (b.Config is null) return maps.Begin(server, b.Seed, b.Size, MapRenderService.WorldConfig(server));
            WorldConfigs.Validate(b.Config); // ще не збережені налаштування з конструктора
            return maps.Begin(server, b.Seed, b.Size, b.Config.ToJsonString());
        });
        api.MapPost("/servers/{id}/map-preview/live", (string id, ServerManager servers, MapRenderService maps) => maps.RenderLiveAsync(servers.Get(id)));
        api.MapPost("/map-preview/jobs/{job:int}/cancel", (int job, MapRenderService maps) => maps.Cancel(job));
        // Імʼя картинки містить хеш усього, від чого вона залежить, тому браузер може тримати її вічно.
        api.MapGet("/map-preview/{key}.png", (string key, HttpContext c, MapRenderService maps) =>
        {
            c.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.File(maps.ImagePath(key), "image/png");
        });
        api.MapDelete("/map-preview/{key}", (string key, MapRenderService maps) => maps.Delete(key));
        return api;
    }

    record MapRequest(int Seed, int Size, JsonObject? Config = null);
}

/// <summary>Памʼятка на карті. X росте на схід, Z на північ, центр карти 0, 0.</summary>
public record Monument(string Name, string Type, string Prefab, double X, double Z);

/// <summary>
/// Готова картинка: /api/map-preview/{Key}.png. Навколо карти гра малює 500 пікселів моря з кожного боку,
/// тож сама карта займає Pixels - 1000 пікселів.
/// </summary>
public record MapRender(string Key, int Seed, int Size, int Pixels, string Basis, double Seconds, DateTime Created, IReadOnlyList<Monument> Monuments, bool Live = false);

/// <summary>Стан роботи: queued, starting, generating, done, failed, cancelled.</summary>
public record MapJob(int Id, string ServerId, int Seed, int Size, string State, double Elapsed, double Estimate, string? Error, MapRender? Result);

/// <summary>
/// Малює карту окремим тимчасовим процесом гри. Він працює у власній теці, де файли гри доступні через
/// посилання: так до нього не потрапляють моди сервера, а його база, логи й картинка не потрапляють до сервера.
/// </summary>
public sealed partial class MapRenderService : IDisposable
{
    const int CacheLimit = 60;
    const int MapPixels = 2000;
    /// <summary>Сервер із гравцями малює меншу картинку, бо доти стоїть.</summary>
    const int LivePixels = 1000;
    // Решту тек гра створює або змінює сама, вони тимчасовому процесу не потрібні.
    static readonly string[] GameDirs = ["Bundles", "RustDedicated_Data", "MonoBleedingEdge", "D3D12"];

    readonly string _dir;
    readonly ServerManager _servers;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly CancellationTokenSource _closing = new();
    readonly List<Job> _jobs = [];
    int _nextId;

    /// <summary>Скільки памʼяті вільно, МБ (змінюють тести).</summary>
    public Func<long> FreeMb { get; init; } = () => Machine.TotalRamMb - Machine.UsedRamMb;

    public MapRenderService(ConfigStore store, ServerManager servers)
    {
        _servers = servers;
        _dir = Path.Combine(store.CacheDir, "maps");
        Directory.CreateDirectory(_dir);
        // Лишилося, якщо панель минулого разу завершили примусово.
        foreach (var work in Directory.GetDirectories(_dir, "work-*")) RemoveStage(work);
    }

    sealed class Job(int id, string serverId, string key, int seed, int size, double estimate, CancellationTokenSource cts)
    {
        public readonly int Id = id;
        public readonly string ServerId = serverId, Key = key;
        public readonly CancellationTokenSource Cts = cts;
        public readonly Stopwatch Clock = new();
        public string State = "queued";
        public string? Error;
        public Task<MapRender> Task = null!;
        public DateTime? Finished;
        public bool Active => Finished is null;
        public MapJob View() => new(Id, ServerId, seed, size, State, Clock.Elapsed.TotalSeconds, estimate, Error,
            Task is { IsCompletedSuccessfully: true } ? Task.Result : null);
    }

    // ---- Для інших частин панелі ----

    /// <summary>
    /// Повертає картинку карти й памʼятки: з кешу або малює нову. Одночасно малюється одна карта, решта чекає в черзі.
    /// worldConfigJson: налаштування генерації (клас WorldConfig гри) або null для звичайної карти.
    /// </summary>
    public Task<MapRender> RenderAsync(ServerInstance server, int seed, int size, string? worldConfigJson, CancellationToken ct)
    {
        var (key, basis, config) = Prepare(server, seed, size, worldConfigJson);
        return Read(key) is { } ready ? Task.FromResult(ready) : Enqueue(server, key, basis, seed, size, config, ct).Task;
    }

    /// <summary>Те саме, але не чекає: сторінка стежить за роботою через View.</summary>
    public MapJob Begin(ServerInstance server, int seed, int size, string? worldConfigJson)
    {
        var (key, basis, config) = Prepare(server, seed, size, worldConfigJson);
        if (Read(key) is { } ready)
        {
            File.SetLastWriteTimeUtc(MetaPath(key), DateTime.UtcNow); // нагору в списку переглянутих
            return new MapJob(0, server.Config.Id, seed, size, "done", 0, 0, null, ready);
        }
        lock (_jobs)
            if (_jobs.FirstOrDefault(j => j.Active && j.Key == key) is { } same) return same.View();
        return Enqueue(server, key, basis, seed, size, config, default).View();
    }

    /// <summary>Налаштування генерації, з якими запускається сервер.</summary>
    public static string? WorldConfig(ServerInstance server) => File.Exists(server.WorldConfigPath) ? File.ReadAllText(server.WorldConfigPath) : null;

    public void Cancel(int id)
    {
        lock (_jobs) _jobs.FirstOrDefault(j => j.Active && j.Id == id)?.Cts.Cancel();
    }

    public object View(ServerInstance server)
    {
        var s = server.Config.Settings;
        string? basis = null;
        try { basis = Basis(server, Normalize(WorldConfig(server))); } catch (PanelException) { /* зіпсований файл налаштувань: покаже спроба намалювати */ }
        MapJob[] jobs;
        lock (_jobs)
        {
            _jobs.RemoveAll(j => j.Finished < DateTime.UtcNow.AddMinutes(-10));
            jobs = [.. _jobs.Select(j => j.View())];
        }
        return new
        {
            basis, jobs, maps = List(),
            liveKey = server.State == ServerState.Running ? LiveKey(server) : null,
            estimates = new[] { 1000, 2000, 3000, 4000, 5000, 6000 }.Select(size => new { size, seconds = Estimate(size), memoryMb = NeedMb(size) }),
            customMap = s.LevelUrl != "" || s.Level != "Procedural Map"
        };
    }

    // ---- Кеш ----

    string MetaPath(string key) => Path.Combine(_dir, key + ".json");

    public string ImagePath(string key)
    {
        var path = Path.Combine(_dir, key + ".png");
        return KeyFormat().IsMatch(key) && File.Exists(path) ? path : throw new PanelException("Цієї картинки вже немає. Намалюйте карту ще раз.");
    }

    MapRender? Read(string key)
    {
        try { return File.Exists(Path.Combine(_dir, key + ".png")) ? JsonSerializer.Deserialize<MapRender>(File.ReadAllText(MetaPath(key))) : null; }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    List<MapRender> List() => new DirectoryInfo(_dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc)
        .Select(f => Read(Path.GetFileNameWithoutExtension(f.Name))).OfType<MapRender>().ToList();

    public void Delete(string key)
    {
        if (!KeyFormat().IsMatch(key)) return;
        File.Delete(MetaPath(key));
        File.Delete(Path.Combine(_dir, key + ".png"));
    }

    MapRender Store(MapRender map, string png)
    {
        var target = Path.Combine(_dir, map.Key + ".png");
        File.Move(png, target, true);
        var head = new byte[24];
        using (var f = File.OpenRead(target)) f.ReadExactly(head);
        map = map with { Pixels = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(16)) }; // ширина із заголовка PNG
        File.WriteAllText(MetaPath(map.Key), JsonSerializer.Serialize(map));
        foreach (var old in List().Skip(CacheLimit)) Delete(old.Key);
        return map;
    }

    static string Hash(params object?[] parts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', parts))))[..20];

    /// <summary>Від чого, крім seed і розміру, залежить карта: версія гри й налаштування генерації.</summary>
    static string Basis(ServerInstance server, string? config)
    {
        var steam = Path.Combine(server.Dir, "steamapps", "appmanifest_258550.acf");
        var build = File.Exists(steam) ? BuildId().Match(File.ReadAllText(steam)) : Match.Empty;
        if (build.Success) return Hash(build.Groups[1].Value, config);
        var game = new FileInfo(Path.Combine(server.Dir, "RustDedicated_Data", "Managed", "Assembly-CSharp.dll"));
        return Hash(game.Exists ? $"{game.Length} {game.LastWriteTimeUtc.Ticks}" : "", config);
    }

    static (string Key, string Basis, string? Config) Prepare(ServerInstance server, int seed, int size, string? json)
    {
        if (size is < 1000 or > 6000) throw new PanelException("Розмір карти: допустимо від 1000 до 6000.");
        // Із seed 0 гра сама обирає інший, тож картинка не збіглася б із картою сервера.
        if (seed < 1) throw new PanelException($"Seed: допустимо від 1 до {int.MaxValue}.");
        if (server.State == ServerState.NotInstalled || !File.Exists(server.ExePath)) throw new PanelException("Спершу встановіть сервер.");
        var config = Normalize(json);
        var basis = Basis(server, config);
        return (Hash(basis, seed, size), basis, config);
    }

    static string? Normalize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject config) throw new JsonException();
            // Порядок полів у файлі й на сторінці різний, а карта та сама.
            var text = new JsonObject(config.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))).ToJsonString();
            return text == "{}" ? null : text;
        }
        catch (JsonException) { throw new PanelException("Налаштування генерації карти пошкоджено."); }
    }

    // ---- Черга ----

    Job Enqueue(ServerInstance server, string key, string basis, int seed, int size, string? config, CancellationToken ct)
    {
        CheckMemory(size);
        var job = new Job(Interlocked.Increment(ref _nextId), server.Config.Id, key, seed, size, Estimate(size), CancellationTokenSource.CreateLinkedTokenSource(ct, _closing.Token));
        job.Task = Task.Run(() => RunAsync(job, server, basis, seed, size, config));
        _ = job.Task.ContinueWith(t => _ = t.Exception, TaskScheduler.Default); // помилку показує сторінка
        lock (_jobs) _jobs.Add(job);
        return job;
    }

    async Task<MapRender> RunAsync(Job job, ServerInstance server, string basis, int seed, int size, string? config)
    {
        var ct = job.Cts.Token;
        try
        {
            await _gate.WaitAsync(ct);
            try
            {
                if (Read(job.Key) is not { } map) // таку саму карту могла щойно намалювати попередня робота
                {
                    CheckMemory(size);
                    job.State = "starting";
                    job.Clock.Start();
                    map = await DrawAsync(job, server, basis, seed, size, config, ct);
                }
                job.State = "done";
                return map;
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) { job.State = "cancelled"; throw; }
        catch (Exception e)
        {
            job.State = "failed";
            job.Error = e is PanelException ? e.Message : $"Не вдалося намалювати карту: {e.Message}";
            throw e as PanelException ?? new PanelException(job.Error);
        }
        finally { job.Clock.Stop(); job.Finished = DateTime.UtcNow; }
    }

    void CheckMemory(int size)
    {
        var (need, free) = (NeedMb(size), FreeMb());
        if (free < need)
            throw new PanelException($"Замало вільної памʼяті: для цієї карти треба {need / 1024.0:0.#} ГБ, а вільно {free / 1024.0:0.#} ГБ. Закрийте зайві програми або виберіть меншу карту.");
    }

    /// <summary>Скільки памʼяті треба для карти. Виміряно: 2,3 ГБ для 1000 і 4,7 ГБ для 3500, решта росте з площею.</summary>
    public static int NeedMb(int size) => 2600 + size * size / 4900;

    /// <summary>Приблизний час у секундах. Після першої карти рахуємо за швидкістю саме цього ПК.</summary>
    double Estimate(int size)
    {
        static double Typical(int size) => 60 + size * size / 45000.0;
        var known = List().Where(m => m.Seconds > 0).OrderBy(m => Math.Abs(m.Size - size)).FirstOrDefault();
        return Typical(size) * (known is null ? 1 : known.Seconds / Typical(known.Size));
    }

    // ---- Процес гри ----

    async Task<MapRender> DrawAsync(Job job, ServerInstance server, string basis, int seed, int size, string? config, CancellationToken ct)
    {
        var stage = Path.Combine(_dir, $"work-{job.Id}-{Environment.ProcessId}");
        try
        {
            if (server.State == ServerState.Installing) throw Busy();
            Prepare(server.Dir, stage);
            var root = Directory.CreateDirectory(Path.Combine(stage, "server", "preview")).FullName;
            if (config is not null)
            {
                File.WriteAllText(Path.Combine(root, "world.json"), config);
                if (JsonNode.Parse(config) is JsonObject rules && WorldConfigs.HasCounts(rules)) WorldConfigs.InstallMapRules(stage);
            }

            var (rconPort, password) = (FreePort(ProtocolType.Tcp), Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));
            var log = Path.Combine(stage, "log.txt");
            var info = new ProcessStartInfo(Path.Combine(stage, "RustDedicated.exe")) { WorkingDirectory = stage, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in Arguments(seed, size, rconPort, password, log, config is not null)) info.ArgumentList.Add(a);

            using var jobObject = new JobObject(Rules.AffinityMask(Cores(server)), NeedMb(size) * 3L / 2 << 20, killOnClose: true);
            using var p = Process.Start(info)!;
            try
            {
                jobObject.Assign(p);
                p.PriorityClass = ProcessPriorityClass.BelowNormal; // щоб не заважати серверам, на яких грають
                var (monuments, reply) = await AskAsync(job, server, p, rconPort, password, size, ct);
                var png = Path.Combine(stage, $"map_{size}_{seed}.png");
                if (!File.Exists(png)) throw new PanelException($"Гра не змогла намалювати карту: {reply}");
                return Store(new MapRender(job.Key, seed, size, 0, basis, Math.Round(job.Clock.Elapsed.TotalSeconds), DateTime.UtcNow, monuments), png);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (File.Exists(log)) try { File.Copy(log, Path.Combine(_dir, "last-error.log"), true); } catch (IOException) { }
                throw;
            }
            finally
            {
                try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                await p.WaitForExitAsync(CancellationToken.None);
            }
        }
        finally { await RemoveStageAsync(stage); }
    }

    static PanelException Busy() => new("Панель зараз змінює файли цього сервера. Намалюйте карту, коли вона закінчить.");

    static PanelException Died() => new("Гра несподівано завершилася, не намалювавши карту. Можливо, забракло памʼяті. Подробиці у файлі last-error.log у теці data, cache, maps.");

    async Task<(List<Monument>, string)> AskAsync(Job job, ServerInstance server, Process p, int port, string password, int size, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromMinutes(40));
        PanelException? reason = null;
        _ = WatchAsync();
        try
        {
            RconClient client;
            // Гра приймає команди ще до генерації, а виконує їх, щойно світ готовий: до того, як відкриє порт гри.
            while (true)
            {
                var attempt = new RconClient();
                try { await attempt.ConnectAsync(port, password, stop.Token); client = attempt; break; }
                catch (Exception e) when (e is System.Net.WebSockets.WebSocketException or HttpRequestException)
                {
                    attempt.Dispose();
                    if (job.Clock.Elapsed > TimeSpan.FromMinutes(10)) throw new PanelException("Гра не запустилася за 10 хвилин.");
                    await Task.Delay(500, stop.Token);
                }
            }
            using (client)
            {
                job.State = "generating";
                var monuments = client.SendAsync("world.monuments", TimeSpan.FromMinutes(40)).WaitAsync(stop.Token);
                var image = client.SendAsync(RenderCommand(size), TimeSpan.FromMinutes(40)).WaitAsync(stop.Token);
                var (table, reply) = (await monuments, await image);
                // Немає відповіді: звʼязок обірвався, бо гра завершилася.
                if (reply is null) throw p.WaitForExit(5000) ? Died() : new PanelException("Гра не відповіла на команду намалювати карту.");
                return (ParseMonuments(table), reply);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw reason ?? new PanelException("Гра малювала карту понад 40 хвилин, тому панель її зупинила.");
        }
        finally { stop.Cancel(); }

        async Task WatchAsync()
        {
            try
            {
                while (reason is null)
                {
                    await Task.Delay(500, stop.Token);
                    if (p.HasExited) reason = Died();
                    // Оновлення гри не змогло б замінити файли, які тримає цей процес.
                    else if (server.State == ServerState.Installing) reason = Busy();
                }
                stop.Cancel();
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
        }
    }

    static string[] Arguments(int seed, int size, int rconPort, string password, string log, bool config) =>
    [
        // Без Steam: тимчасовий сервер не зʼявляється в списку серверів гри.
        "-batchmode", "-nographics", "-nosteam", "-disable-server-occlusion", "-logfile", log,
        "+server.ip", "127.0.0.1", "+server.port", $"{FreePort(ProtocolType.Udp)}", "+server.queryport", $"{FreePort(ProtocolType.Udp)}",
        "+rcon.ip", "127.0.0.1", "+rcon.port", $"{rconPort}", "+rcon.password", password, "+rcon.web", "1", "+app.port", "-1",
        "+server.identity", "preview", "+server.hostname", "preview", "+server.maxplayers", "1",
        "+server.level", "Procedural Map", "+server.seed", $"{seed}", "+server.worldsize", $"{size}",
        // Гра типово викладає карту на сервер Facepunch.
        "+server.autouploadmap", "false", "+server.autouploadmapimages", "false",
        // Для картинки не потрібні шляхи NPC і кораблів та копія карти на диску.
        "+aimanager.nav_disable", "true", "+baseboat.generate_paths", "false", "+world.cache", "false",
        .. config ? new[] { "+world.configfile", "world.json" } : [] // шлях від теки identity
    ];

    static string RenderCommand(int size, int pixels = MapPixels) =>
        string.Create(CultureInfo.InvariantCulture, $"world.rendermap {Math.Min(1, (double)pixels / size):0.####}");

    /// <summary>Ядра, які не віддано серверам, що зараз працюють. Якщо таких немає, ядра цього сервера.</summary>
    int[] Cores(ServerInstance server)
    {
        var busy = _servers.All.Where(s => s.State is ServerState.Starting or ServerState.Running or ServerState.Stopping).SelectMany(s => s.Config.Settings.Cores);
        var free = Enumerable.Range(0, Machine.CpuCount).Except(busy).ToArray();
        return free.Length > 0 ? free : server.Config.Settings.Cores;
    }

    static int FreePort(ProtocolType type)
    {
        using var s = new Socket(AddressFamily.InterNetwork, type == ProtocolType.Tcp ? SocketType.Stream : SocketType.Dgram, type);
        s.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)s.LocalEndPoint!).Port;
    }

    static void Prepare(string server, string stage)
    {
        Directory.CreateDirectory(stage);
        foreach (var file in Directory.GetFiles(server))
            if (Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".dll" or ".json") File.Copy(file, Path.Combine(stage, Path.GetFileName(file)));
        foreach (var name in GameDirs)
            if (Directory.Exists(Path.Combine(server, name))) Junction(Path.Combine(stage, name), Path.Combine(server, name));
    }

    /// <summary>Посилання на теку. На відміну від символічного, не потребує прав адміністратора, але .NET його створювати не вміє.</summary>
    static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        if (p.ExitCode != 0 || !Directory.Exists(link)) throw new PanelException("Не вдалося підготувати тимчасову теку для карти.");
    }

    static async Task RemoveStageAsync(string stage)
    {
        // Windows ще мить тримає файли процесу, що завершився.
        for (var i = 0; i < 20 && !RemoveStage(stage); i++) await Task.Delay(250);
    }

    static bool RemoveStage(string stage)
    {
        try
        {
            if (!Directory.Exists(stage)) return true;
            // Спершу самі посилання, без вмісту: за ними файли гри справжнього сервера.
            foreach (var dir in new DirectoryInfo(stage).GetDirectories())
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(dir.FullName, false);
            Directory.Delete(stage, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // ---- Сервер, що працює ----

    // Карта не змінюється, доки працює той самий процес.
    static string LiveKey(ServerInstance server) => Hash("live", server.Config.Id, server.Config.PidStarted);

    /// <summary>Малює карту сервера, що працює, без другого процесу. На цю мить гра завмирає для гравців.</summary>
    public async Task<MapRender> RenderLiveAsync(ServerInstance server)
    {
        if (server.State != ServerState.Running) throw new PanelException("Спершу запустіть сервер.");
        var key = LiveKey(server);
        await _liveGate.WaitAsync(_closing.Token);
        try
        {
            if (Read(key) is { } ready) return ready;
            var monuments = ParseMonuments(await server.QueryAsync("world.monuments"));
            var reply = await server.QueryAsync(RenderCommand(server.Config.Settings.WorldSize, LivePixels), TimeSpan.FromMinutes(3));
            // Розмір і seed беремо з назви файлу: налаштування могли змінити вже після запуску.
            var name = SavedMap().Match(reply);
            var png = Path.Combine(server.Dir, name.Value);
            if (!name.Success || !File.Exists(png)) throw new PanelException($"Гра не змогла намалювати карту: {reply}");
            return Store(new MapRender(key, (int)uint.Parse(name.Groups[2].Value), int.Parse(name.Groups[1].Value), 0, "", 0, DateTime.UtcNow, monuments, true), png);
        }
        finally { _liveGate.Release(); }
    }
    readonly SemaphoreSlim _liveGate = new(1, 1);

    public static List<Monument> ParseMonuments(string? table) => MonumentRow().Matches(table ?? "").Select(m =>
    {
        double N(int group) => double.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
        var name = m.Groups[2].Value.Trim();
        if (name == "") name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Path.GetFileNameWithoutExtension(m.Groups[3].Value).Replace('_', ' '));
        return new Monument(name, m.Groups[1].Value, m.Groups[3].Value, N(4), N(5));
    }).ToList();

    // У шляху підстанцій є пробіл: assets/…/power substations/….
    [GeneratedRegex(@"^(\S+)[ \t]+(.*?)[ \t]*(assets/.+?\.prefab|\S+\.prefab)\s+\((-?[\d.]+), -?[\d.]+, (-?[\d.]+)\)", RegexOptions.Multiline)] private static partial Regex MonumentRow();
    [GeneratedRegex(@"map_(\d+)_(\d+)\.png")] private static partial Regex SavedMap();
    [GeneratedRegex("^[0-9a-f]{20}$")] private static partial Regex KeyFormat();
    [GeneratedRegex("\"buildid\"\\s+\"(\\d+)\"")] private static partial Regex BuildId();

    /// <summary>Зупиняє гру й прибирає тимчасову теку. Процес не переживе панель, навіть якщо її завершать примусово: див. JobObject.</summary>
    public void Dispose()
    {
        _closing.Cancel();
        Task[] active;
        lock (_jobs) active = [.. _jobs.Where(j => j.Active).Select(j => (Task)j.Task)];
        try { Task.WaitAll(active, TimeSpan.FromSeconds(10)); } catch (AggregateException) { }
    }
}
