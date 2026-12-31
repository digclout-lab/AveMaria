// Імітація RustDedicated.exe для тестів: пише лог і відповідає через WebRCON.
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

string Arg(string name) => args[Array.IndexOf(args, name) + 1];
var gate = new Lock();
void Log(string text)
{
    lock (gate)
    {
        using var f = new FileStream(Arg("-logfile"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        f.Write(Encoding.UTF8.GetBytes(text + "\n"));
    }
}
Log($"Loading {Arg("+server.hostname")}");
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k => k.ListenLocalhost(int.Parse(Arg("+rcon.port"))));
var app = builder.Build();
app.UseWebSockets();
app.Map("/{password}", async (HttpContext c, string password) =>
{
    if (password != Arg("+rcon.password")) { c.Response.StatusCode = 401; return; }
    using var ws = await c.WebSockets.AcceptWebSocketAsync();
    var buffer = new byte[8192];
    while (true)
    {
        var r = await ws.ReceiveAsync(buffer, default);
        if (r.MessageType == WebSocketMessageType.Close) return;
        using var doc = JsonDocument.Parse(buffer.AsMemory(0, r.Count));
        var command = doc.RootElement.GetProperty("Message").GetString()!;
        var reply = command.Split(' ')[0] switch
        {
            "serverinfo" => """{"Hostname":"fake","MaxPlayers":50,"Players":3,"Framerate":60.0}""",
            "status" => "players : 3 (50 max)\nпривіт",
            "affinity" => System.Diagnostics.Process.GetCurrentProcess().ProcessorAffinity.ToString("X"),
            "server.save" => "Saving complete",
            _ => ""
        };
        if (command == "server.save")
        {
            var world = Path.Combine("server", Arg("+server.identity"));
            Directory.CreateDirectory(world);
            File.WriteAllText(Path.Combine(world, "fake.sav"), $"{DateTime.UtcNow:O}");
            Log("World saved");
        }
        if (command.StartsWith("harmony.load ")) Log(command.EndsWith("Broken") ? "[HarmonyLoader Broken] Failed to patch all hooks: test" : $"[HarmonyLoader x] Loaded harmony mod 'x.{command[13..]}'");
        if (command == "quit") { Log("Quitting"); Environment.Exit(0); }
        if (command == "crash") Environment.Exit(3);
        if (command == "eat")
            try { while (true) { Native.Eat(16 << 20); await Task.Delay(10); } }
            catch (OutOfMemoryException) { Environment.Exit(unchecked((int)0xC0000017)); } // справжній сервер теж падає
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { Message = reply, Identifier = doc.RootElement.GetProperty("Identifier").GetInt32(), Type = "Generic", Stacktrace = "" }),
            WebSocketMessageType.Text, true, default);
    }
});
app.Lifetime.ApplicationStarted.Register(() => Log("Server startup complete"));
app.Run();

// Памʼять поза збирачем сміття: .NET сам обмежує купу 75% ліміту Job Object, а Unity ні.
static unsafe class Native
{
    public static void Eat(nuint bytes) =>
        System.Runtime.InteropServices.NativeMemory.Fill(System.Runtime.InteropServices.NativeMemory.Alloc(bytes), bytes, 1);
}
