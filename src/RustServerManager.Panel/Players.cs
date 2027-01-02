using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <summary>Гравці онлайн, бани, права.</summary>
public static class PlayersFeature
{
    public static IServiceCollection AddPlayers(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapPlayers(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/servers/{id}/players");
        g.MapGet("", (string id, ServerManager m) => Players.ReadAsync(m.Get(id))).AllowModerator();
        g.MapPost("/{steamId}/kick", (string id, string steamId, KickBody b, ServerManager m) => Players.KickAsync(m.Get(id), steamId, b.Reason)).AllowModerator();
        g.MapPost("/{steamId}/ban", (string id, string steamId, BanBody b, ServerManager m) => Players.BanAsync(m.Get(id), steamId, b.Name, b.Reason, b.Hours)).AllowModerator();
        g.MapPost("/{steamId}/unban", (string id, string steamId, ServerManager m) => Players.UnbanAsync(m.Get(id), steamId)).AllowModerator();
        g.MapPost("/{steamId}/role", (string id, string steamId, RoleBody b, ServerManager m) => Players.SetRoleAsync(m.Get(id), steamId, b.Name, b.Role));
        g.MapGet("/{steamId}/address", async (string id, string steamId, ServerManager m) => new { address = await Players.AddressAsync(m.Get(id), steamId) });
        g.MapGet("/chat", (string id, ServerManager m) => Players.ChatAsync(m.Get(id)));
        g.MapPost("/say", (string id, SayBody b, ServerManager m) => Players.SayAsync(m.Get(id), b.Text));
        return api;
    }

    record KickBody(string? Reason);
    record BanBody(string? Name, string? Reason, int? Hours);
    record RoleBody(string? Name, string? Role);
    record SayBody(string? Text);
}

/// <param name="Owner">SteamID власника гри, якщо гравець грає через сімейний доступ.</param>
/// <param name="Bot">Не справжній гравець: команди за SteamID на нього не діють.</param>
public record OnlinePlayer(string SteamId, string Name, int Ping, int Seconds, double Health, double Violations, bool Muted, string? Owner, bool Bot);
/// <param name="Expires">Час Unix, null: назавжди.</param>
public record PlayerBan(string SteamId, string Name, string Reason, long? Expires);
/// <param name="Role">owner або moderator, як у командах гри ownerid і moderatorid.</param>
public record StaffMember(string SteamId, string Name, string Role);
/// <param name="Online">null, якщо сервер не працює.</param>
public record PlayersView(OnlinePlayer[]? Online, PlayerBan[] Bans, StaffMember[] Staff);
public record ChatLine(long Time, string SteamId, string Name, string Text, bool Server);

/// <summary>
/// На запущеному сервері все робить гра командами, на зупиненому панель править cfg/bans.cfg і cfg/users.cfg:
/// запущена гра переписує ці файли зі своєї памʼяті, тож правки в них загубилися б.
/// </summary>
public static partial class Players
{
    const int MaxHours = 24 * 3650; // більший строк гра не приймає
    static readonly string[] Roles = ["owner", "moderator"];

    public static async Task<PlayersView> ReadAsync(ServerInstance s)
    {
        var staff = ReadStaff(s);
        if (s.State != ServerState.Running) return new(null, ReadBans(s, staff), staff);
        var online = ParseOnline(await s.QueryAsync("playerlist"));
        return new([.. online.Select(p => p.Player)], ParseBans(await s.QueryAsync("bans")), staff);
    }

    public static async Task<string> AddressAsync(ServerInstance s, string steamId)
    {
        CheckId(steamId);
        return ParseOnline(await s.QueryAsync("playerlist")).FirstOrDefault(p => p.Player.SteamId == steamId).Address
            ?? throw new PanelException("Гравець уже вийшов із сервера.");
    }

    public static async Task KickAsync(ServerInstance s, string steamId, string? reason)
    {
        CheckId(steamId);
        // Якщо гравця з таким SteamID немає, гра шукає його ж серед імен і може вигнати іншого.
        var player = await FindAsync(s, steamId) ?? throw new PanelException("Гравець уже вийшов із сервера.");
        reason = Clean(reason);
        var reply = await s.QueryAsync($"kick {steamId}" + (reason == "" ? "" : $" \"{reason}\""));
        if (!reply.StartsWith("Kicked")) throw new PanelException("Гравець уже вийшов із сервера.");
        s.Log.Add("panel", $"Гравця {Clean(player.Name)} ({steamId}) вигнано.");
    }

    public static async Task BanAsync(ServerInstance s, string steamId, string? name, string? reason, int? hours)
    {
        CheckId(steamId);
        if (hours is < 1 or > MaxHours) throw new PanelException("Виберіть строк від 1 години до 10 років.");
        var view = await ReadAsync(s);
        var player = view.Online?.FirstOrDefault(p => p.SteamId == steamId);
        if (view.Bans.Any(b => b.SteamId == steamId)) throw new PanelException("Гравця вже заблоковано. Щоб змінити строк чи причину, спершу розблокуйте його.");
        // Гра мовчки замінила б права баном, а разом із гравцем блокує і власника гри в сімейному доступі.
        if (view.Staff.Any(p => p.SteamId == steamId || p.SteamId == player?.Owner))
            throw new PanelException("Цей гравець або власник його копії гри має права на сервері. Спершу заберіть права.");
        name = Clean(player?.Name ?? name);
        reason = Clean(reason);
        if (reason == "EAC") reason = "EAC."; // бани з причиною рівно EAC гра не зберігає у файл
        var expires = hours is { } h ? DateTimeOffset.UtcNow.AddHours(h).ToUnixTimeSeconds() : -1;
        var command = $"banid {steamId} \"{(name == "" ? NoName : name)}\" \"{(reason == "" ? NoReason : reason)}\" {expires}";
        if (s.State == ServerState.Running)
        {
            await s.QueryAsync(command);
            if (ParseBans(await s.QueryAsync("bans")).All(b => b.SteamId != steamId)) throw new PanelException("Сервер не виконав команду.");
            await SaveAsync(s);
        }
        else await EditAsync(s, () =>
        {
            Rewrite(UsersPath(s), steamId, null);
            Rewrite(BansPath(s), steamId, command);
        });
        s.Log.Add("panel", $"Гравця {(name == "" ? steamId : name)} ({steamId}) заблоковано.");
    }

    public static async Task UnbanAsync(ServerInstance s, string steamId)
    {
        CheckId(steamId);
        if (s.State == ServerState.Running)
        {
            await s.QueryAsync($"unban {steamId}");
            if (ParseBans(await s.QueryAsync("bans")).Any(b => b.SteamId == steamId)) throw new PanelException("Сервер не виконав команду.");
            await SaveAsync(s);
        }
        else await EditAsync(s, () => Rewrite(BansPath(s), steamId, null));
        s.Log.Add("panel", $"Гравця {steamId} розблоковано.");
    }

    /// <param name="role">owner, moderator або null, щоб забрати права.</param>
    public static async Task SetRoleAsync(ServerInstance s, string steamId, string? name, string? role)
    {
        CheckId(steamId);
        if (role is not null && !Roles.Contains(role)) throw new PanelException("Виберіть, які права дати.");
        var view = await ReadAsync(s);
        var old = view.Staff.FirstOrDefault(p => p.SteamId == steamId);
        if (old?.Role == role) return;
        // Гра мовчки зняла б бан, коли видає права.
        if (role is not null && view.Bans.Any(b => b.SteamId == steamId)) throw new PanelException("Гравця заблоковано. Спершу розблокуйте його.");
        name = Clean(view.Online?.FirstOrDefault(p => p.SteamId == steamId)?.Name ?? (string.IsNullOrWhiteSpace(name) ? old?.Name : name));
        var command = role is null ? $"remove{old!.Role} {steamId}" : $"{role}id {steamId} \"{(name == "" ? NoName : name)}\" \"{NoReason}\"";
        if (s.State == ServerState.Running)
        {
            await s.QueryAsync(command); // ці команди гра одразу зберігає у users.cfg
            if (ReadStaff(s).FirstOrDefault(p => p.SteamId == steamId)?.Role != role) throw new PanelException("Сервер не виконав команду.");
        }
        else await EditAsync(s, () => Rewrite(UsersPath(s), steamId, role is null ? null : command));
        s.Log.Add("panel", $"Права гравця {steamId} змінено.");
    }

    public static async Task SayAsync(ServerInstance s, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new PanelException("Введіть повідомлення.");
        if (text.Length > 500) throw new PanelException("Повідомлення: не більше 500 символів.");
        await s.SayAsync(text);
    }

    /// <summary>Останні повідомлення спільного чату. Чати команд і кланів приватні, їх панель не показує.</summary>
    public static async Task<ChatLine[]> ChatAsync(ServerInstance s) =>
        s.State == ServerState.Running ? ParseChat(await s.QueryAsync("chat.tail 200")) : [];

    // ---- Відповіді гри ----

    public static (OnlinePlayer Player, string Address)[] ParseOnline(string json) => Parse(json, p =>
    {
        var id = Text(p, "SteamID");
        var owner = Text(p, "OwnerSteamID");
        return (new OnlinePlayer(id, Text(p, "DisplayName"), (int)Number(p, "Ping"), (int)Number(p, "ConnectedSeconds"),
            Number(p, "Health"), Number(p, "ViolationLevel"), p.TryGetProperty("IsMuted", out var muted) && muted.ValueKind == JsonValueKind.True,
            owner != id && SteamId().IsMatch(owner) ? owner : null, !SteamId().IsMatch(id)), Text(p, "Address"));
    });

    public static PlayerBan[] ParseBans(string json) => [.. Parse(json, b => Ban(Text(b, "steamid"), Text(b, "username"), Text(b, "notes"), (long)Number(b, "expiry"))).Where(Active)];

    public static ChatLine[] ParseChat(string json) =>
        [.. Parse(json, c => (Channel: (int)Number(c, "Channel"), Line: new ChatLine((long)Number(c, "Time"), Text(c, "UserId"), Text(c, "Username"), Text(c, "Message"), Number(c, "Channel") == 2)))
            .Where(c => c.Channel is 0 or 2 or 4).Select(c => c.Line).TakeLast(50)]; // 0 спільний, 2 сервер, 4 локальний

    static T[] Parse<T>(string json, Func<JsonElement, T> read)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return [.. doc.RootElement.EnumerateArray().Select(read)];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new PanelException("Панель не зрозуміла відповідь сервера."); }
    }

    static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString()! : v.ToString() : "";
    static double Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    static async Task<OnlinePlayer?> FindAsync(ServerInstance s, string steamId) =>
        ParseOnline(await s.QueryAsync("playerlist")).Select(p => p.Player).FirstOrDefault(p => p.SteamId == steamId);

    /// <summary>banid і unban змінюють лише памʼять гри. Без збереження бан зник би після збою.</summary>
    static async Task SaveAsync(ServerInstance s) => await s.QueryAsync("server.writecfg");

    // ---- Файли ----

    const string NoName = "unnamed", NoReason = "no reason"; // так порожні поля пише сама гра

    static string BansPath(ServerInstance s) => Path.Combine(Path.GetDirectoryName(s.CfgPath)!, "bans.cfg");
    static string UsersPath(ServerInstance s) => Path.Combine(Path.GetDirectoryName(s.CfgPath)!, "users.cfg");

    static PlayerBan Ban(string id, string name, string reason, long expiry) =>
        new(id, name == NoName ? "" : name, reason == NoReason ? "" : reason, expiry > 0 ? expiry : null);
    static bool Active(PlayerBan b) => b.Expires is not { } at || at > DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    static PlayerBan[] ReadBans(ServerInstance s, StaffMember[] staff) =>
        [.. ReadLines(BansPath(s)).Select(Tokens).Where(t => Command(t) == "banid" && t.Length > 1)
            .Select(t => Ban(t[1], At(t, 2), At(t, 3), long.TryParse(At(t, 4), out var at) ? at : -1))
            // users.cfg гра читає другим, і права скасовують бан.
            .Where(b => Active(b) && staff.All(p => p.SteamId != b.SteamId)).DistinctBy(b => b.SteamId)];

    static StaffMember[] ReadStaff(ServerInstance s) =>
        [.. ReadLines(UsersPath(s)).Select(Tokens).Where(t => Command(t) is "ownerid" or "moderatorid" && t.Length > 1)
            .Select(t => new StaffMember(t[1], At(t, 2) == NoName ? "" : At(t, 2), Command(t)[..^2]))
            .GroupBy(p => p.SteamId).Select(g => g.Last())];

    static string At(string[] tokens, int i) => tokens.Length > i ? tokens[i] : "";
    static string Command(string[] tokens) => tokens.Length == 0 ? "" : tokens[0].ToLowerInvariant().Replace("global.", "");

    /// <summary>Ділить рядок так, як це робить гра: лапку закриває лапка, перед якою немає \.</summary>
    static string[] Tokens(string line) =>
        [.. Token().Matches(line).Select(m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Replace("\\\"", "\"").Trim())];

    static string[] ReadLines(string path)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return [.. reader.ReadToEnd().Split('\n').Select(l => l.Trim()).Where(l => l != "")];
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
    }

    /// <summary>Прибирає рядки про гравця і додає новий. Решта рядків і коментарі лишаються.</summary>
    static void Rewrite(string path, string steamId, string? line)
    {
        var old = ReadLines(path);
        var next = old.Where(l => Tokens(l) is not [_, var id, ..] t || id != steamId || Command(t) is not ("banid" or "ownerid" or "moderatorid" or "skipqueueid")).ToList();
        if (line is not null) next.Add(line);
        if (next.SequenceEqual(old)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path + ".tmp", next);
        File.Move(path + ".tmp", path, true);
    }

    static async Task EditAsync(ServerInstance s, Action edit)
    {
        if (s.State is ServerState.Starting or ServerState.Stopping || s.RestartPending) throw new PanelException("Зачекайте, доки сервер запуститься або зупиниться.");
        // Доки файли змінюються, сервер не можна запустити.
        await s.WhileStoppedAsync("Зміна списку гравців", _ => { edit(); return Task.CompletedTask; });
    }

    // ---- Перевірка введеного ----

    static void CheckId(string steamId)
    {
        if (!SteamId().IsMatch(steamId)) throw new PanelException("SteamID має 17 цифр і починається з 7656119.");
    }

    /// <summary>
    /// Імʼя й причина стоять у лапках у команді та у файлах гри. Гра не екранує \ наприкінці тексту,
    /// тому лапки й \ замінено на схожі знаки, а керівні символи прибрано.
    /// </summary>
    public static string Clean(string? text, int max = 200)
    {
        text = string.Concat((text ?? "").Where(c => !char.IsControl(c))).Replace('"', '\'').Replace('\\', '/').Trim();
        if (text.Length > max) text = text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)].Trim();
        return text;
    }

    [GeneratedRegex(@"\A7656119[0-9]{10}\z")] private static partial Regex SteamId();
    [GeneratedRegex(@"\s*(?:""(.*?)(?<!\\)""|(\S+))")] private static partial Regex Token();
}
