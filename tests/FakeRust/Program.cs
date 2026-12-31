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
            "world.monuments" => "type       name          prefab                                 pos                   \nBuilding   Launch Site   assets/monument/launch_site_1.prefab   (-430.28, 0.00, 419.12) \nLighthouse Lighthouse    assets/monument/lighthouse.prefab      (92.86, 0.00, -71.72)   \nBuilding                 assets/monument/ice_lake_4.prefab      (1.00, 0.00, 2.00)      ",
            "world.rendermap" => RenderMap(),
            _ => ""
        };
        if (command == "server.save") Log("World saved");
        if (command.StartsWith("harmony.load ")) Log(command.EndsWith("Broken") ? "[HarmonyLoader Broken] Failed to patch all hooks: test" : $"[HarmonyLoader x] Loaded harmony mod 'x.{command[13..]}'");
        if (command == "quit") { Log("Quitting"); Environment.Exit(0); }
        if (command.StartsWith("world.rendermap") && Arg("+server.seed") == "14") await Task.Delay(Timeout.Infinite); // карта, що ніколи не домалюється
        if (command == "crash" || command.StartsWith("world.rendermap") && Arg("+server.seed") == "13") Environment.Exit(3);
        if (command == "eat")
            try { while (true) { Native.Eat(16 << 20); await Task.Delay(10); } }
            catch (OutOfMemoryException) { Environment.Exit(unchecked((int)0xC0000017)); } // справжній сервер теж падає
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { Message = reply, Identifier = doc.RootElement.GetProperty("Identifier").GetInt32(), Type = "Generic", Stacktrace = "" }),
            WebSocketMessageType.Text, true, default);
    }
});
// Однотонний PNG потрібного розміру в поточній теці, як робить гра.
string RenderMap()
{
    var file = Path.Combine(Environment.CurrentDirectory, $"map_{Arg("+server.worldsize")}_{Arg("+server.seed")}.png");
    var seed = int.Parse(Arg("+server.seed"));
    const int side = 3000;
    var raw = new byte[(side * 3 + 1) * side];
    for (var y = 0; y < side; y++)
        for (var x = 0; x < side; x++)
        {
            var land = Math.Pow(x - 1500, 2) + Math.Pow(y - 1500, 2) < Math.Pow(700 + 120 * Math.Sin(seed + Math.Atan2(y - 1500, x - 1500) * 5), 2);
            var at = y * (side * 3 + 1) + 1 + x * 3;
            (raw[at], raw[at + 1], raw[at + 2]) = land ? ((byte)90, (byte)110, (byte)60) : ((byte)11, (byte)58, (byte)75);
        }
    using var f = File.Create(file);
    f.Write([137, 80, 78, 71, 13, 10, 26, 10]);
    Chunk("IHDR", [0, 0, side >> 8, side & 255, 0, 0, side >> 8, side & 255, 8, 2, 0, 0, 0]);
    using var packed = new MemoryStream();
    using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Fastest, true)) z.Write(raw);
    Chunk("IDAT", packed.ToArray());
    Chunk("IEND", []);
    return $"Saved map render to: {file}";

    void Chunk(string type, byte[] data)
    {
        byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
        f.Write([(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
        f.Write(body);
        var crc = uint.MaxValue;
        foreach (var b in body) { crc ^= b; for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
        crc = ~crc;
        f.Write([(byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc]);
    }
}
app.Lifetime.ApplicationStarted.Register(() => Log("Server startup complete"));
app.Run();

// Памʼять поза збирачем сміття: .NET сам обмежує купу 75% ліміту Job Object, а Unity ні.
static unsafe class Native
{
    public static void Eat(nuint bytes) =>
        System.Runtime.InteropServices.NativeMemory.Fill(System.Runtime.InteropServices.NativeMemory.Alloc(bytes), bytes, 1);
}
