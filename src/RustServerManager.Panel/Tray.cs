using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace RustServerManager.Panel;

/// <summary>Значок біля годинника: клік відкриває панель у браузері, права кнопка показує меню.</summary>
public sealed class Tray : IDisposable
{
    const uint Close = 0x0010, LeftUp = 0x0202, RightUp = 0x0205, Callback = 0x8001;
    const int OpenItem = 1, ExitItem = 2;

    readonly Action _open, _exit;
    readonly string _openText, _exitText;
    readonly WndProc _proc; // поле не дає збирачу сміття прибрати делегат, який викликає Windows
    readonly Thread _thread;
    readonly ManualResetEventSlim _ready = new();
    nint _window, _icon;
    uint _taskbarCreated;
    long _lastOpen;

    public Tray(string webRoot, Action open, Action exit)
    {
        (_open, _exit) = (open, exit);
        var texts = Texts(webRoot, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        _openText = Translate(texts, "Відкрити панель");
        _exitText = Translate(texts, "Закрити панель");
        _proc = OnMessage;
        _thread = new Thread(Run) { IsBackground = true, Name = "tray" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
    }

    /// <summary>Переклади мовою Windows, а якщо такої немає, англійською. null: українська.</summary>
    public static Dictionary<string, string>? Texts(string webRoot, string language)
    {
        if (language == "uk") return null;
        var file = Path.Combine(webRoot, "lang", language + ".json");
        if (!File.Exists(file)) file = Path.Combine(webRoot, "lang", "en.json");
        return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) : null;
    }

    static string Translate(Dictionary<string, string>? texts, string text) => texts?.GetValueOrDefault(text) ?? text;

    public void Dispose()
    {
        if (_window != 0) PostMessage(_window, Close, 0, 0);
        if (Thread.CurrentThread != _thread) _thread.Join(2000); // меню закриває панель із цього самого потоку
    }

    void Run()
    {
        try
        {
            ExtractIconEx(Environment.ProcessPath!, 0, 0, out _icon, 1);
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            var windowClass = new WindowClass { Size = (uint)Marshal.SizeOf<WindowClass>(), Proc = Marshal.GetFunctionPointerForDelegate(_proc), Instance = GetModuleHandle(null), ClassName = "Rust Server Manager PROTray" };
            RegisterClassEx(ref windowClass);
            _window = CreateWindowEx(0, windowClass.ClassName, "Rust Server Manager PRO", 0, 0, 0, 0, 0, 0, 0, windowClass.Instance, 0);
            if (_window != 0) Notify(add: true);
        }
        finally { _ready.Set(); }
        if (_window == 0) return;
        while (GetMessage(out var m, 0, 0, 0) > 0) DispatchMessage(ref m);
    }

    nint OnMessage(nint window, uint message, nint w, nint l)
    {
        if (message == Callback && (uint)l == LeftUp) Open();
        else if (message == Callback && (uint)l == RightUp) ShowMenu();
        else if (message == _taskbarCreated && message != 0) Notify(add: true); // Провідник перезапустився
        else if (message == Close)
        {
            Notify(add: false);
            DestroyIcon(_icon);
            DestroyWindow(window);
            PostQuitMessage(0);
        }
        else return DefWindowProc(window, message, w, l);
        return 0;
    }

    void Open()
    {
        // Подвійний клік не має відкривати дві вкладки.
        if (Environment.TickCount64 - _lastOpen < 1000) return;
        _lastOpen = Environment.TickCount64;
        try { _open(); }
        catch (System.ComponentModel.Win32Exception) { /* браузера за замовчуванням немає */ }
    }

    void ShowMenu()
    {
        var menu = CreatePopupMenu();
        AppendMenu(menu, 0, OpenItem, _openText);
        AppendMenu(menu, 0, ExitItem, _exitText);
        SetMenuDefaultItem(menu, OpenItem, 0);
        GetCursorPos(out var p);
        SetForegroundWindow(_window); // інакше меню не закриється від кліку повз нього
        var chosen = TrackPopupMenuEx(menu, 0x0100 | 0x0002, p.X, p.Y, _window, 0); // RETURNCMD | RIGHTBUTTON
        DestroyMenu(menu);
        if (chosen == OpenItem) Open();
        else if (chosen == ExitItem) _exit();
    }

    void Notify(bool add)
    {
        var data = new NotifyData { Size = (uint)Marshal.SizeOf<NotifyData>(), Window = _window, Id = 1, Flags = 1 | 2 | 4, Callback = Callback, Icon = _icon, Tip = "Rust Server Manager PRO", Info = "", InfoTitle = "" };
        ShellNotifyIcon(add ? 0u : 2u, ref data);
    }

    delegate nint WndProc(nint window, uint message, nint w, nint l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        public uint Size, Style;
        public nint Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NotifyData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public Point Point; public uint Private; }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] static extern bool ShellNotifyIcon(uint action, ref NotifyData data);
    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode)] static extern uint ExtractIconEx(string file, int index, nint large, out nint small, uint count);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WindowClass c);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] static extern nint CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] static extern nint DefWindowProc(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] static extern int GetMessage(out Message message, nint window, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostMessage(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)] static extern bool AppendMenu(nint menu, uint flags, nint id, string text);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern bool SetMenuDefaultItem(nint menu, uint item, uint byPosition);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint area);
}
