using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;

namespace RustServerManager.Panel;

/// <summary>Один сервер Rust: процес, консоль і довгі операції.</summary>
public sealed class ServerInstance : IDisposable
{
    public const string Identity = "rsmpro";
    const int MaxCrashes = 3;
    static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(10);

    readonly ConfigStore _store;
    readonly SteamCmd _steam;
    readonly OxideService _oxide;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly CancellationTokenSource _panelClosing = new();
    readonly List<DateTime> _crashes = [];

    Process? _process;
    JobObject? _job; // null, якщо панель підʼєдналася до сервера, запущеного раніше
    RconClient? _rcon;
    Task _run = Task.CompletedTask;
    CancellationTokenSource? _restart;
    CancellationTokenSource? _operation;
    ServerSettings? _launched;
    volatile bool _intentional;
    volatile bool _loaded;

    public ServerConfig Config { get; private set; }
    public ServerState State { get; private set; }
    public string? Activity { get; private set; }
    public ConsoleLog Log { get; } = new();
    public History CpuHistory { get; } = new();
    public string Dir => _store.ServerDir(Config.Id);
    public string ExePath => Path.Combine(Dir, "RustDedicated.exe");
    public string CfgPath => Path.Combine(Dir, "server", Identity, "cfg", "server.cfg");
    /// <summary>Налаштування генерації карти (клас WorldConfig гри). Файлу немає: звичайна карта.</summary>
    public string WorldConfigPath => Path.Combine(Dir, "server", Identity, "rsmpro-world.json");
    string LogPath => Path.Combine(Dir, "rsmpro.log");

    public int Players { get; private set; }
    public double Fps { get; private set; }
    public double CpuPercent { get; private set; }
    public long MemoryMb { get; private set; }
    public bool RestartPending => _restart is not null;
    public bool NeedsRestart => _launched is { } l && State is ServerState.Starting or ServerState.Running
        && JsonSerializer.Serialize(_launched) != JsonSerializer.Serialize(Config.Settings);
    /// <summary>Пауза перед автоперезапуском (коротша в тестах).</summary>
    public TimeSpan RestartDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Подія для сповіщень: started, stopped, crashed, wiped, updated, failed.</summary>
    public event Action<ServerInstance, string, string>? Event;
    public void Raise(string kind, string text)
    {
        try { Event?.Invoke(this, kind, text); }
        catch (Exception e) { Log.Add("error", e.Message); }
    }

    public ServerInstance(ServerConfig config, ConfigStore store, SteamCmd steam, OxideService oxide)
    {
        (Config, _store, _steam, _oxide) = (config, store, steam, oxide);
        State = IdleState();
        Reattach();
    }

    ServerState IdleState() => Config.Installed && File.Exists(ExePath) && !SteamCmd.IsPartial(Dir) ? ServerState.Stopped : ServerState.NotInstalled;

    public void Update(Func<ServerConfig, ServerConfig> change)
    {
        var next = change(Config);
        _store.Save(next);
        Config = next;
    }

    // ---- Процес ----

    public void Start()
    {
        using var _ = Enter();
        StartCore();
    }

    void StartCore()
    {
        CancelPendingRestart();
        if (State == ServerState.NotInstalled) throw new PanelException("Спершу встановіть сервер.");
        if (State != ServerState.Stopped) throw new PanelException("Сервер уже працює.");
        var s = Config.Settings;
        if (!Rules.Levels.Contains(s.Level)) throw new PanelException($"Карти {s.Level} у Rust більше немає. Виберіть іншу карту в налаштуваннях і збережіть їх.");
        CheckPortsFree(s);

        Directory.CreateDirectory(Path.GetDirectoryName(CfgPath)!);
        if (File.Exists(LogPath)) File.Move(LogPath, LogPath + ".prev", true);

        var info = new ProcessStartInfo(ExePath) { WorkingDirectory = Dir, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in Arguments()) info.ArgumentList.Add(a);

        var job = new JobObject(Rules.AffinityMask(s.Cores), (long)s.MemoryMb << 20);
        Process p;
        try { p = Process.Start(info)!; }
        catch (Win32Exception e) { job.Dispose(); throw new PanelException($"Не вдалося запустити RustDedicated.exe: {e.Message}"); }
        try { job.Assign(p); }
        catch (Win32Exception e)
        {
            // Без лімітів сервер міг би зайняти весь ПК, тому не залишаємо його працювати.
            p.Kill(true);
            p.Dispose();
            job.Dispose();
            throw new PanelException($"Windows не дозволила обмежити ресурси сервера: {e.Message}");
        }

        Update(c => c with { Pid = p.Id, PidStarted = p.StartTime.Ticks });
        _launched = s;
        Log.Add("panel", $"Запуск. Ядра: {string.Join(", ", s.Cores)}. Памʼять: до {s.MemoryMb} МБ.");
        _job = job;
        Watch(p, 0);
    }

    IEnumerable<string> Arguments()
    {
        var s = Config.Settings;
        string[] map = s.LevelUrl != "" ? ["+server.levelurl", s.LevelUrl]
            // Гра шукає файл лише у своїй теці server/<identity>, тож повний шлях їй не підходить.
            : WorldConfigs.ForStart(this) is { } world ? ["+world.configfile", Path.GetFileName(world)] : [];
        return
        [
            "-batchmode", "-nographics", "-logfile", LogPath,
            "+server.ip", "0.0.0.0", "+server.port", $"{s.GamePort}", "+server.queryport", $"{s.QueryPort}",
            "+rcon.ip", "127.0.0.1", "+rcon.port", $"{s.RconPort}", "+rcon.password", Config.RconPassword, "+rcon.web", "1",
            "+app.port", $"{s.AppPort}",
            "+server.identity", Identity, "+server.hostname", s.Name, "+server.description", s.Description,
            "+server.level", s.Level, "+server.seed", $"{s.Seed}", "+server.worldsize", $"{s.WorldSize}",
            "+server.maxplayers", $"{s.MaxPlayers}", "+server.saveinterval", $"{s.SaveInterval}", .. map
        ];
    }

    static void CheckPortsFree(ServerSettings s)
    {
        var ip = IPGlobalProperties.GetIPGlobalProperties();
        var tcp = ip.GetActiveTcpListeners().Select(e => e.Port).ToHashSet();
        var udp = ip.GetActiveUdpListeners().Select(e => e.Port).ToHashSet();
        foreach (var (port, used) in new[] { (s.GamePort, udp), (s.QueryPort, udp), (s.RconPort, tcp), (s.AppPort, tcp) })
            if (used.Contains(port)) throw new PanelException($"Порт {port} уже зайнятий іншою програмою. Змініть його в налаштуваннях.");
    }

    /// <summary>Знаходить сервер, що працював, доки панель була закрита.</summary>
    void Reattach()
    {
        if (Config.Pid is not { } pid) return;
        try
        {
            var p = Process.GetProcessById(pid);
            if (p.StartTime.Ticks == Config.PidStarted)
            {
                Log.Add("panel", "Панель знову підключилася до сервера, що вже працює.");
                var length = File.Exists(LogPath) ? new FileInfo(LogPath).Length : 0;
                Watch(p, Math.Max(0, length - 65536));
                return;
            }
            p.Dispose();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { /* процесу вже немає */ }
        Update(c => c with { Pid = null });
    }

    void Watch(Process p, long logOffset)
    {
        _process = p;
        _intentional = false;
        _loaded = false;
        State = ServerState.Starting;
        _run = Task.Run(() => RunAsync(p, logOffset));
    }

    async Task RunAsync(Process p, long logOffset)
    {
        using var exited = CancellationTokenSource.CreateLinkedTokenSource(_panelClosing.Token);
        var tail = TailAsync(logOffset, exited.Token);
        var rcon = RconAsync(exited.Token);
        var usage = SampleAsync(p, exited.Token);
        try { await p.WaitForExitAsync(_panelClosing.Token); }
        catch (OperationCanceledException) { return; } // панель закривається, сервер працює далі

        exited.Cancel();
        await Task.WhenAll(tail, rcon, usage);
        string code;
        try { code = $"0x{p.ExitCode:X}"; } catch (InvalidOperationException) { code = "невідомий"; }
        var peakMb = _job is { } job ? job.PeakBytes() >> 20 : MemoryMb;
        var nearLimit = peakMb > (_launched ?? Config.Settings).MemoryMb * 0.9;
        _job?.Dispose();
        _job = null;

        _process = null;
        p.Dispose();
        (Players, Fps, CpuPercent, MemoryMb, _launched) = (0, 0, 0, 0, null);
        Update(c => c with { Pid = null });
        if (_intentional)
        {
            Log.Add("panel", "Сервер зупинено.");
            Raise("stopped", "Сервер зупинено.");
        }
        else
        {
            Raise("crashed", $"Сервер несподівано завершився, код {code}.");
            Log.Add("error", $"Сервер несподівано завершився, код {code}.");
            if (nearLimit) Log.Add("error", "Імовірно, серверу забракло виділеної памʼяті.");
            ScheduleRestart();
        }
        State = ServerState.Stopped; // останнім: відтепер дозволено новий запуск
    }

    void ScheduleRestart()
    {
        if (!Config.Settings.AutoRestart) return;
        _crashes.RemoveAll(t => DateTime.UtcNow - t > CrashWindow);
        _crashes.Add(DateTime.UtcNow);
        if (_crashes.Count > MaxCrashes)
        {
            Log.Add("error", $"Понад {MaxCrashes} збої за 10 хвилин. Автоперезапуск зупинено.");
            _crashes.Clear();
            return;
        }
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_panelClosing.Token);
        _restart = cts;
        Log.Add("panel", $"Перезапуск через {RestartDelay.TotalSeconds:0} с.");
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(RestartDelay, cts.Token);
                await _gate.WaitAsync(cts.Token);
                try { if (!cts.IsCancellationRequested) StartCore(); }
                finally { _gate.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Add("error", $"Перезапуск не вдався: {e.Message}"); }
            finally { Interlocked.CompareExchange(ref _restart, null, cts); }
        });
    }

    void CancelPendingRestart() => Interlocked.Exchange(ref _restart, null)?.Cancel();

    async Task TailAsync(long offset, CancellationToken ct)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var bytes = new byte[32768];
        var chars = new char[32768 + 4];
        var line = new StringBuilder();
        var filter = new LogFilter(Config.RconPassword);
        var last = false;
        while (true)
        {
            try
            {
                if (File.Exists(LogPath))
                {
                    using var f = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    f.Position = offset;
                    int n;
                    while ((n = f.Read(bytes)) > 0)
                    {
                        offset += n;
                        var count = decoder.GetChars(bytes, 0, n, chars, 0);
                        foreach (var c in chars.AsSpan(0, count))
                        {
                            if (c != '\n') { line.Append(c); continue; }
                            if (line.ToString().Contains("Server startup complete")) _loaded = true;
                            if (filter.Next(line.ToString()) is { } text) Log.Add("log", text);
                            line.Clear();
                        }
                    }
                }
            }
            catch (IOException) { /* файл тимчасово недоступний, повторимо */ }
            if (last) break;
            try { await Task.Delay(250, ct); }
            catch (OperationCanceledException) { last = true; } // дочитати останні рядки
        }
        if (line.Length > 0 && filter.Next(line.ToString()) is { } rest) Log.Add("log", rest);
    }

    async Task RconAsync(CancellationToken ct)
    {
        long? answered = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var client = new RconClient();
                try
                {
                    await client.ConnectAsync(Config.Settings is var s && _launched is { } l ? l.RconPort : s.RconPort, Config.RconPassword, ct);
                    _rcon = client;
                    while (client.Connected && !ct.IsCancellationRequested)
                    {
                        // Rust відповідає ще до того, як завантажить обʼєкти зі збереження: збережений у цю мить
                        // світ був би майже порожній. Тому чекаємо рядок у журналі, а якщо гра колись
                        // перестане його писати, то 10 хвилин від першої відповіді.
                        if (await client.SendAsync("serverinfo", TimeSpan.FromSeconds(5)) is { } reply && ReadInfo(reply)
                            && State == ServerState.Starting
                            && (_loaded || Stopwatch.GetElapsedTime(answered ??= Stopwatch.GetTimestamp()) > TimeSpan.FromMinutes(10)))
                        {
                            State = ServerState.Running;
                            Log.Add("panel", "Сервер готовий.");
                            Raise("started", "Сервер готовий.");
                        }
                        await Task.Delay(State == ServerState.Starting ? 1000 : 5000, ct);
                    }
                }
                catch (Exception e) when (e is System.Net.WebSockets.WebSocketException or HttpRequestException) { }
                _rcon = null;
                await Task.Delay(2000, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally { _rcon = null; }
    }

    bool ReadInfo(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            Players = doc.RootElement.GetProperty("Players").GetInt32();
            Fps = doc.RootElement.GetProperty("Framerate").GetDouble();
            return true;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return false; }
    }

    async Task SampleAsync(Process p, CancellationToken ct)
    {
        try
        {
            var (cpu, at) = (p.TotalProcessorTime, Stopwatch.GetTimestamp());
            while (true)
            {
                await Task.Delay(1000, ct);
                p.Refresh();
                var (cpu2, at2) = (p.TotalProcessorTime, Stopwatch.GetTimestamp());
                var cores = (_launched ?? Config.Settings).Cores.Length;
                // 100% означає, що зайнято всі виділені ядра.
                CpuPercent = Math.Clamp((cpu2 - cpu) / Stopwatch.GetElapsedTime(at, at2) * 100 / cores, 0, 100);
                // Ліміт Job Object рахує саме приватну (commit) памʼять.
                MemoryMb = p.PrivateMemorySize64 >> 20;
                (cpu, at) = (cpu2, at2);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or Win32Exception) { }
    }

    /// <summary>Зберігає світ і зупиняє сервер. Якщо він не відповідає, завершує примусово.</summary>
    public async Task StopAsync()
    {
        using var _ = Enter();
        await StopCore();
    }

    public async Task RestartAsync()
    {
        using var _ = Enter();
        await StopCore();
        StartCore();
    }

    async Task StopCore()
    {
        CancelPendingRestart();
        var p = _process;
        if (p is null) return;
        _intentional = true;
        var ready = State == ServerState.Running;
        State = ServerState.Stopping;
        if (ready && _rcon is { } rcon)
        {
            Log.Add("panel", "Збереження світу і зупинка.");
            if (await rcon.SendAsync("server.save", TimeSpan.FromSeconds(30)) is null)
                Log.Add("error", "Сервер не підтвердив збереження світу.");
            _ = rcon.SendAsync("quit", TimeSpan.FromSeconds(5));
            if (await Task.WhenAny(_run, Task.Delay(TimeSpan.FromSeconds(60))) == _run) return;
            Log.Add("error", "Сервер не завершився за 60 с. Примусова зупинка.");
        }
        try { p.Kill(true); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* уже завершився */ }
        await _run;
    }

    public async Task CommandAsync(string command)
    {
        command = command.Trim();
        if (command.Length is 0 or > 2000) throw new PanelException("Введіть команду.");
        if (_rcon is not { Connected: true } rcon)
            throw new PanelException("Консоль приймає команди, коли сервер запущено. Зачекайте на завантаження світу.");
        Log.Add("cmd", command);
        if (command.Split(' ')[0].ToLowerInvariant() is "quit" or "global.quit") _intentional = true;
        if (await rcon.SendAsync(command, TimeSpan.FromSeconds(10)) is { Length: > 0 } reply)
            Log.Add("reply", reply.TrimEnd());
    }

    /// <summary>Виконує команду без запису в консоль і повертає відповідь.</summary>
    public async Task<string> QueryAsync(string command, TimeSpan? timeout = null)
    {
        if (_rcon is not { Connected: true } rcon)
            throw new PanelException("Консоль приймає команди, коли сервер запущено. Зачекайте на завантаження світу.");
        return await rcon.SendAsync(command, timeout ?? TimeSpan.FromSeconds(10)) ?? throw new PanelException("Сервер не відповів на команду.");
    }

    /// <summary>Пише повідомлення всім гравцям у чат.</summary>
    public async Task SayAsync(string text)
    {
        text = string.Concat(text.Where(c => !char.IsControl(c))).Trim();
        if (text == "") return;
        await QueryAsync($"say {text}"); // гра показує в чаті все після say дослівно, і лапки теж
        Log.Add("panel", $"Повідомлення гравцям: {text}");
    }

    // ---- Встановлення та моди (лише на зупиненому сервері) ----

    public void Install() => _ = InstallAsync();

    /// <summary>Встановлює або оновлює Rust, а з ним і uMod. Завершується разом із роботою, помилку кидає далі.</summary>
    public Task InstallAsync() => Background("Встановлення Rust", async ct =>
    {
        try { await _steam.InstallAsync(Dir, Log, t => Activity = t, ct); }
        catch (Exception e) when (e is not OperationCanceledException && Config.Installed && SteamCmd.IsPartial(Dir))
        {
            throw new BrokenInstallException($"Rust оновлено не до кінця, запускати сервер не можна. Натисніть «Встановити», щоб довантажити решту. Причина: {e.Message}");
        }
        if (!File.Exists(ExePath)) throw new PanelException("SteamCMD завершився, але RustDedicated.exe не знайдено.");
        Update(c => c with { Installed = true });
        Log.Add("panel", "Rust встановлено.");
        if (Config.OxideVersion is null) return;
        // Оновлення Rust стирає файли uMod.
        try { await InstallOxide(ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new BrokenInstallException($"Rust оновлено, але uMod не встановлено ({e.Message}). Встановіть uMod ще раз перед запуском, інакше плагіни не працюватимуть.");
        }
    });

    public void InstallOxide() => _ = InstallOxideAsync();
    public Task InstallOxideAsync() { RequireInstalled(); return Background("Встановлення uMod", InstallOxide); }

    async Task InstallOxide(CancellationToken ct)
    {
        Activity = "Встановлення uMod";
        var version = await _oxide.InstallAsync(Dir, ct);
        Update(c => c with { OxideVersion = version });
        Log.Add("panel", $"uMod {version} встановлено.");
    }

    public void RemoveOxide()
    {
        RequireInstalled();
        _ = Background("Видалення uMod", async ct =>
        {
            OxideService.RemoveFiles(Dir);
            // uMod підміняє файли гри. Доки оригінали не повернуто, сервер не можна запускати.
            Update(c => c with { OxideVersion = null, Installed = false });
            await _steam.InstallAsync(Dir, Log, t => Activity = t, ct);
            Update(c => c with { Installed = true });
            Log.Add("panel", "uMod видалено. Плагіни та їхні дані збережено в теці oxide.");
        });
    }

    void RequireInstalled()
    {
        if (State == ServerState.NotInstalled) throw new PanelException("Спершу встановіть сервер.");
    }

    /// <summary>
    /// Довга робота з файлами зупиненого сервера. Доки вона триває, сервер не можна запустити.
    /// Якщо сервер зайнятий або працює, кидає PanelException одразу. Помилку роботи записує в консоль і кидає далі.
    /// </summary>
    public Task WhileStoppedAsync(string title, Func<CancellationToken, Task> work) => Background(title, work);

    /// <summary>Текст стану, який панель показує під час довгої роботи.</summary>
    public void SetActivity(string text) => Activity = text;

    Task Background(string title, Func<CancellationToken, Task> work)
    {
        var gate = Enter();
        if (State is not (ServerState.Stopped or ServerState.NotInstalled))
        {
            gate.Dispose();
            throw new PanelException("Спершу зупиніть сервер.");
        }
        CancelPendingRestart();
        var cts = _operation = CancellationTokenSource.CreateLinkedTokenSource(_panelClosing.Token);
        State = ServerState.Installing;
        Activity = title;
        Log.Add("panel", title + "…");
        var task = Task.Run(async () =>
        {
            try { await work(cts.Token); }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { Log.Add("panel", $"{title}: скасовано."); throw; }
            catch (Exception e) { Log.Add("error", $"{title}: {e.Message}"); throw; }
            finally
            {
                _operation = null;
                Activity = null;
                State = IdleState();
                gate.Dispose();
            }
        });
        _ = task.ContinueWith(t => _ = t.Exception, TaskScheduler.Default); // помилку вже записано в консоль
        return task;
    }

    public void CancelOperation() => _operation?.Cancel();

    /// <summary>Видаляє файли сервера. Повертає керування, коли теки вже немає.</summary>
    public void DeleteFiles()
    {
        using var _ = Enter();
        CancelPendingRestart();
        if (State is not (ServerState.Stopped or ServerState.NotInstalled)) throw new PanelException("Спершу зупиніть сервер.");
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PanelException($"Не вдалося видалити файли: {e.Message}");
        }
        _store.Delete(Config.Id);
    }

    Releaser Enter() => _gate.Wait(0) ? new Releaser(_gate) : throw new PanelException("Зачекайте, доки завершиться поточна дія.");

    sealed class Releaser(SemaphoreSlim gate) : IDisposable { public void Dispose() => gate.Release(); }

    /// <summary>Відʼєднує панель. Сам сервер продовжує працювати.</summary>
    public void Dispose() => _panelClosing.Cancel();
}
