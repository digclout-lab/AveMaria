using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace RustServerManager.Panel;

/// <summary>Програма не має вікна, тому повідомляє про себе через браузер, вікно помилки або файл журналу.</summary>
public static class Desktop
{
    public static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    public static void ShowError(string text) => MessageBox(0, text, "Rust Server Manager PRO", 0x10);

    /// <summary>true: порт уже зайняла раніше запущена панель.</summary>
    public static async Task<bool> AlreadyRunningAsync(int port)
    {
        if (!IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port && IPAddress.IsLoopback(e.Address))) return false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            return (await http.GetStringAsync($"http://localhost:{port}/api/session")).Contains("\"configured\"");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    static extern int MessageBox(nint owner, string text, string title, uint type);
}

/// <summary>Попередження й помилки панелі у файлі data/panel.log.</summary>
public sealed class FileLog(string path) : ILoggerProvider, ILogger
{
    const long MaxSize = 2 * 1024 * 1024;
    readonly Lock _lock = new();

    public ILogger CreateLogger(string category) => this;
    public IDisposable? BeginScope<T>(T state) where T : notnull => null;
    public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning;
    public void Dispose() { }

    public void Log<T>(LogLevel level, EventId id, T state, Exception? e, Func<T, Exception?, string> format)
    {
        if (!IsEnabled(level)) return;
        lock (_lock)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > MaxSize) File.Move(path, path + ".prev", true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level}: {format(state, e)}{(e is null ? "" : "\n" + e)}\n");
            }
            catch (IOException) { /* журнал не має зупиняти панель */ }
        }
    }
}
