using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace RustServerManager.Panel;

/// <param name="Available">Панель запущена як зібрана RustServerManagerPRO.exe, тож її можна записати в автозапуск.</param>
/// <param name="Other">Записано іншу копію панелі: шлях до неї.</param>
/// <param name="OtherMissing">Тієї копії вже немає на диску.</param>
/// <param name="Blocked">Запис є, але людина вимкнула його в Диспетчері завдань.</param>
public record AutostartStatus(bool Available, bool Enabled, string? Other, bool OtherMissing, bool Blocked);

/// <summary>Запис Rust Server Manager PRO в автозапуску поточного користувача Windows.</summary>
public class WindowsAutostart(string exe, bool available, string key = WindowsAutostart.RunKey)
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "Rust Server Manager PRO";
    string ApprovedKey => key == RunKey ? @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run" : key + "Approved";

    public AutostartStatus Status()
    {
        using var run = Registry.CurrentUser.OpenSubKey(key);
        if (run?.GetValue(Name) is not string command) return new(available, false, null, false, false);
        var path = command.StartsWith('"') ? command[1..].Split('"')[0] : command.Split(" --")[0];
        if (!path.Equals(exe, StringComparison.OrdinalIgnoreCase)) return new(available, false, path, !File.Exists(path), false);
        // Диспетчер завдань не чіпає сам запис, а ставить поруч позначку: непарний перший байт означає «вимкнено».
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return new(available, true, null, false, approved?.GetValue(Name) is byte[] { Length: > 0 } mark && (mark[0] & 1) == 1);
    }

    public AutostartStatus Set(bool enabled)
    {
        if (!available) throw new PanelException("Автозапуск можна змінити лише в зібраній програмі RustServerManagerPRO.exe.");
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(key);
            if (enabled) run.SetValue(Name, $"\"{exe}\" --OpenBrowser false");
            else run.DeleteValue(Name, false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new PanelException("Windows не дозволила змінити автозапуск.");
        }
        return Status();
    }
}

/// <summary>Коли людина увійшла у Windows. Tolerance: наскільки може відрізнятися той самий вхід.</summary>
public record Logon(DateTime At, TimeSpan Tolerance)
{
    /// <summary>
    /// Час завантаження системи не підходить: зі швидким запуском Windows лічильник не скидається після вимкнення ПК.
    /// Час входу новий після кожного вимкнення, перезавантаження і виходу з облікового запису.
    /// </summary>
    public static Logon Current()
    {
        const int logonTime = 200, size = 216; // WTSINFOW
        if (WTSQuerySessionInformation(0, -1, 24, out var info, out var bytes))
            try
            {
                if (bytes >= size && Marshal.ReadInt64(info, logonTime) is > 0 and var time) return new(DateTime.FromFileTimeUtc(time), TimeSpan.Zero);
            }
            finally { WTSFreeMemory(info); }
        // Сеанс без входу (служба, планувальник): лишається час завантаження, він трохи пливе.
        return new(DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64), TimeSpan.FromMinutes(5));
    }

    public bool Same(DateTime at) => (at - At).Duration() <= Tolerance;

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW")]
    static extern bool WTSQuerySessionInformation(nint server, int session, int kind, out nint info, out int bytes);
    [DllImport("wtsapi32.dll")]
    static extern void WTSFreeMemory(nint info);
}

/// <summary>
/// Запускає сервери разом із панеллю: по черзі й лише раз після входу у Windows. Тож сервер, який людина зупинила,
/// не запуститься через оновлення чи повторне відкриття панелі, а недороблену чергу панель продовжить.
/// </summary>
public sealed class ServerAutostart(ConfigStore store, ServerManager servers, IHostApplicationLifetime lifetime, ILogger<ServerAutostart> logger) : BackgroundService
{
    record Saved(DateTime Logon, List<string> Pending);

    readonly string _path = Path.Combine(store.Root, "autostart.json");
    readonly Lock _lock = new();

    /// <summary>Скільки чекати на один сервер, перш ніж узятися за наступний.</summary>
    public TimeSpan Limit { get; init; } = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            // Якщо порт панелі зайнятий, вона одразу закриється, і сервери запускати не можна.
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var _ = lifetime.ApplicationStarted.Register(ready.SetResult);
            await ready.Task.WaitAsync(stop);
            await RunAsync(Logon.Current(), stop);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { logger.LogError(e, "Autostart"); }
    }

    public async Task RunAsync(Logon logon, CancellationToken ct)
    {
        var saved = File.Exists(_path) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path)) : null;
        if (saved is null || !logon.Same(saved.Logon))
            Save(saved = new(logon.At, servers.All.Where(s => s.Config.AutoStart).Select(s => s.Config.Id).ToList()));

        // Людина сама запустила чи зупинила сервер, доки він чекав у черзі: більше його не чіпаємо.
        void Forget(ServerInstance server, string kind, string text)
        {
            if (kind is "started" or "stopped" or "crashed") Take(saved, server.Config.Id);
        }
        servers.Event += Forget;
        try
        {
            while (Next(saved) is { } id)
            {
                Take(saved, id);
                if (servers.All.FirstOrDefault(s => s.Config.Id == id) is { Config.AutoStart: true, State: not (ServerState.NotInstalled or ServerState.Starting or ServerState.Running) } server)
                    await StartAsync(server, ct);
            }
        }
        finally { servers.Event -= Forget; }
    }

    async Task StartAsync(ServerInstance server, CancellationToken ct)
    {
        try
        {
            server.Log.Add("panel", "Запуск разом із панеллю.");
            server.Start();
        }
        catch (Exception e)
        {
            server.Log.Add("error", $"Запуск разом із панеллю: {e.Message}");
            server.Raise("failed", $"Запуск разом із панеллю: {e.Message}");
            return;
        }
        var until = DateTime.UtcNow + Limit;
        while (server.State == ServerState.Starting && DateTime.UtcNow < until) await Task.Delay(500, ct);
    }

    string? Next(Saved saved) { lock (_lock) return saved.Pending.FirstOrDefault(); }
    void Take(Saved saved, string id) { lock (_lock) if (saved.Pending.Remove(id)) Save(saved); }

    void Save(Saved saved)
    {
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(saved));
        File.Move(_path + ".tmp", _path, true);
    }
}

/// <summary>Запуск панелі разом із Windows і серверів разом із панеллю.</summary>
public static class AutostartFeature
{
    record Body(bool Enabled);

    public static IServiceCollection AddAutostart(this IServiceCollection services) => services
        .AddSingleton(p => new WindowsAutostart(Path.Combine(AppContext.BaseDirectory, "RustServerManagerPRO.exe"),
            File.Exists(Path.Combine(AppContext.BaseDirectory, "RustServerManagerPRO.exe")) && Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot")),
            p.GetRequiredService<IConfiguration>()["AutostartKey"] ?? WindowsAutostart.RunKey)) // ключ підміняють для перевірки
        .AddHostedService<ServerAutostart>();

    public static RouteGroupBuilder MapAutostart(this RouteGroupBuilder api)
    {
        api.MapGet("/autostart", (WindowsAutostart w) => w.Status());
        api.MapPut("/autostart", (Body b, WindowsAutostart w) => w.Set(b.Enabled));
        api.MapPut("/servers/{id}/autostart", (string id, Body b, ServerManager servers) => servers.Get(id).Update(c => c with { AutoStart = b.Enabled }));
        return api;
    }
}
