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
if (File.Exists("startup.txt")) Log(File.ReadAllText("startup.txt"));
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k => k.ListenLocalhost(int.Parse(Arg("+rcon.port"))));
var app = builder.Build();
var players = new FakePlayers(Path.Combine("server", Arg("+server.identity"), "cfg"));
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
            _ => FakeOxide.Reply(command) ?? players.Reply(command)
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

/// <summary>Гравці, бани й права. Формат відповідей і файлів знято зі справжнього сервера, поля гравця з класу ConVar.Admin/PlayerInfo.</summary>
class FakePlayers(string cfg)
{
    record Player(string SteamID, string OwnerSteamID, string DisplayName, int Ping, string Address, ulong EntityId, int ConnectedSeconds,
        double ViolationLevel, double CurrentLevel, double Health, object Position, bool IsMuted, ulong TeamID);
    record User(ulong steamid, string group, string username, string notes, long expiry);
    record Message(int Channel, string Text, string UserId, string Username, string Color, long Time);

    static readonly long Start = Environment.TickCount64;
    readonly List<Player> _online =
    [
        New(76561190000000101, "Олена", 24), New(76561190000000102, "<img src=x onerror=alert(1)>\"; quit\\", 88, owner: 76561190000000201),
        New(76561190000000103, "76561190000000104 \u202Eмодератор", 310, muted: true),
    ];
    readonly List<Message> _chat =
    [
        new(0, "Привіт усім! <b>жирний</b>", "76561190000000101", "Олена", "#5af", 1798700000), new(1, "таємниця команди", "76561190000000102", "x", "#5af", 1798700010),
    ];
    readonly Dictionary<ulong, User> _users = [];

    static Player New(ulong id, string name, int ping, ulong owner = 0, bool muted = false) =>
        new($"{id}", $"{(owner == 0 ? id : owner)}", name, ping, "203.0.113.7:50123", id % 1000, 4000, 0, 0, 87.5, new { x = 1.0, y = 2.0, z = 3.0 }, muted, 0);

    public string Reply(string command)
    {
        var parts = command.Split(' ', 2);
        var rest = parts.Length > 1 ? parts[1].Trim() : "";
        // Як у грі: лапку закриває лапка, перед якою немає \.
        var a = System.Text.RegularExpressions.Regex.Matches(rest, """\s*(?:"(.*?)(?<!\\)"|(\S+))""").Select(m => m.Groups[1].Success ? m.Groups[1].Value.Replace("\\\"", "\"") : m.Groups[2].Value).ToArray();
        string At(int i, string none) => a.Length > i ? a[i] : none;
        ulong.TryParse(At(0, ""), out var id);
        var old = _users.GetValueOrDefault(id)?.group;
        switch (parts[0])
        {
            case "playerlist": return Json(_online.Select(p => p with { ConnectedSeconds = p.ConnectedSeconds + (int)((Environment.TickCount64 - Start) / 1000) }));
            case "bans": return Json(_users.Values.Where(u => u.group == "Banned"));
            case "chat.tail": return Json(_chat.Select(m => new { m.Channel, Message = m.Text, m.UserId, m.Username, m.Color, m.Time }));
            case "say": _chat.Add(new(2, rest, "0", "SERVER", "#eee", DateTimeOffset.UtcNow.ToUnixTimeSeconds())); return "";
            case "kick":
                // Немає такого SteamID: гра шукає його на початку імен.
                if ((_online.Find(p => p.SteamID == At(0, "")) ?? _online.Find(p => p.DisplayName.StartsWith(At(0, "")))) is not { } kicked) return "Player not found";
                _online.Remove(kicked);
                return $"Kicked: {kicked.DisplayName}";
            case "banid":
                if (old == "Banned") return $"User {id} is already banned";
                _users[id] = new(id, "Banned", At(1, "unnamed"), At(2, "no reason"), long.TryParse(At(3, ""), out var at) ? at : -1);
                _online.RemoveAll(p => p.SteamID == $"{id}");
                return $"Banned User: {id}";
            case "unban":
                if (old != "Banned") return $"User {id} isn't banned";
                _users.Remove(id);
                return $"Unbanned User: {id}";
            case "ownerid" or "moderatorid":
                _users[id] = new(id, parts[0][..^2], At(1, "unnamed"), At(2, "no reason"), -1);
                Save();
                return $"Added {parts[0][..^2]} {At(1, "unnamed")}, steamid {id}";
            case "removeowner" or "removemoderator":
                if (old != parts[0][6..]) return $"User {id} isn't an owner";
                _users.Remove(id);
                Save();
                return $"Removed Owner: {id}";
            case "server.writecfg": Save(); return "Config Saved";
            default: return "";
        }
    }

    void Save()
    {
        Directory.CreateDirectory(cfg);
        string Q(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";
        File.WriteAllLines(Path.Combine(cfg, "bans.cfg"), _users.Values.Where(u => u.group == "Banned" && u.notes != "EAC").Select(u => $"banid {u.steamid} {Q(u.username)} {Q(u.notes)} {u.expiry}"));
        File.WriteAllLines(Path.Combine(cfg, "users.cfg"), _users.Values.Where(u => u.group != "Banned").Select(u => $"{u.group}id {u.steamid} {Q(u.username)} {Q(u.notes)}"));
    }

    static string Json(object value) => JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true });
}
