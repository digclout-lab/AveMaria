using System.Text;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

public record OxideGroup(string Name, string Title, int Rank, string Parent, List<string> Permissions, int Members);
public record OxideUser(string Id, string Name, List<string> Groups, List<string> Permissions);
public record OxideUsers(int Total, List<OxideUser> Items);
/// <summary>Permissions: дозволи, які зареєстрували завантажені плагіни. Plugins: назви плагінів за першою частиною дозволу.</summary>
public record OxideAccess(List<string> Permissions, Dictionary<string, string> Plugins, List<OxideGroup> Groups);

/// <summary>
/// Групи й дозволи uMod на працюючому сервері. Змінюють їх команди uMod, а читаємо ми його файли oxide.groups.data та
/// oxide.users.data (спершу oxide.save): відповіді команд перекладаються мовою сервера, не мають назв і рангів груп
/// і змішують власні дозволи гравця з дозволами його груп.
/// </summary>
public partial class OxidePermissions(PluginService plugins)
{
    const int Page = 50;

    // ---- Читання ----

    public async Task<OxideAccess> ReadAsync(ServerInstance server)
    {
        Require(server);
        var known = ParseList(await server.QueryAsync("oxide.show perms"));
        await SaveAsync(server);
        var groups = Groups(server);
        var titles = plugins.List(server.Dir).DistinctBy(p => p.Name.ToLowerInvariant()).ToDictionary(p => p.Name.ToLowerInvariant(), p => p.Title);
        return new(known, titles, groups);
    }

    public async Task<OxideUsers> UsersAsync(ServerInstance server, string? query, string? group)
    {
        Require(server);
        await SaveAsync(server);
        var q = query?.Trim() ?? "";
        var found = Users(server).Where(u => (string.IsNullOrEmpty(group) || Has(u.Groups, group))
            && (q == "" || u.Id.Contains(q) || u.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        return new(found.Count, found.OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).Take(Page).ToList());
    }

    /// <summary>Відповідь «Permissions:\na, b, c». Заголовок залежить від мови сервера, тому беремо все після першого рядка.</summary>
    public static List<string> ParseList(string reply) => reply.IndexOf('\n') is >= 0 and var at
        ? reply[(at + 1)..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        : throw new PanelException("uMod не відповів. Можливо, він ще завантажується. Спробуйте за хвилину.");

    // ---- Зміни ----

    public async Task GrantAsync(ServerInstance server, string? group, string? user, string? permission, bool on)
    {
        Require(server);
        var (kind, target) = Target(group, user);
        Safe(permission, "Неприпустима назва дозволу.");
        await ChangeAsync(server, $"oxide.{(on ? "grant" : "revoke")} {kind} \"{target}\" \"{permission}\"", () =>
            Has((kind == "group" ? Find(Groups(server), target)?.Permissions : Users(server).Find(u => u.Id == target)?.Permissions) ?? [], permission!) == on);
    }

    public async Task MemberAsync(ServerInstance server, string? group, string? user, bool on)
    {
        Require(server);
        Target(group, null);
        Target(null, user);
        await ChangeAsync(server, $"oxide.usergroup {(on ? "add" : "remove")} {user} \"{group}\"", () => Has(Users(server).Find(u => u.Id == user)?.Groups ?? [], group!) == on);
    }

    public async Task CreateGroupAsync(ServerInstance server, string? name, string? title)
    {
        Require(server);
        if (!NewName().IsMatch(name ?? "")) throw new PanelException("Імʼя групи може містити лише латинські літери, цифри та знаки _ - . (до 32 символів).");
        CheckTitle(title);
        await SaveAsync(server);
        if (Find(Groups(server), name!) is not null) throw new PanelException("Група з таким імʼям уже є.");
        await ChangeAsync(server, $"oxide.group add \"{name}\" \"{title}\" 0", () => Find(Groups(server), name!) is not null);
    }

    public async Task UpdateGroupAsync(ServerInstance server, string name, string? title, string? parent)
    {
        Require(server);
        Target(name, null);
        CheckTitle(title);
        parent ??= "";
        if (parent != "") Target(parent, null);
        await SaveAsync(server);
        var groups = Groups(server);
        var group = Find(groups, name) ?? throw new PanelException("Такої групи вже немає. Оновіть сторінку.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { group.Name };
        for (var next = parent; next != ""; next = Find(groups, next)?.Parent ?? "")
            if (!seen.Add(next)) throw new PanelException("Вибрана група сама успадковує дозволи від цієї. Виберіть іншу батьківську групу.");

        // Команда set завжди перезаписує і назву, і ранг.
        if (group.Title != title)
            await ChangeAsync(server, $"oxide.group set \"{group.Name}\" \"{title}\" {group.Rank}", () => Find(Groups(server), name)?.Title == title);
        if (!group.Parent.Equals(parent, StringComparison.OrdinalIgnoreCase))
            await ChangeAsync(server, $"oxide.group parent \"{group.Name}\" \"{parent}\"", () => parent.Equals(Find(Groups(server), name)?.Parent, StringComparison.OrdinalIgnoreCase));
    }

    public async Task DeleteGroupAsync(ServerInstance server, string name)
    {
        Require(server);
        Target(name, null);
        if (name.ToLowerInvariant() is "default" or "admin") throw new PanelException("Групи default і admin потрібні самому uMod, їх не можна видалити.");
        await ChangeAsync(server, $"oxide.group remove \"{name}\"", () => Find(Groups(server), name) is null);
    }

    /// <summary>uMod відповідає мовою сервера й інколи звітує про успіх, нічого не змінивши, тому перевіряємо самі дані.</summary>
    static async Task ChangeAsync(ServerInstance server, string command, Func<bool> done)
    {
        var reply = await server.QueryAsync(command);
        await SaveAsync(server);
        if (!done()) throw new PanelException($"uMod не виконав зміну: {reply.Trim()}");
    }

    static async Task SaveAsync(ServerInstance server) => await server.QueryAsync("oxide.save");

    // ---- Перевірки ----

    static void Require(ServerInstance server)
    {
        if (server.Config.OxideVersion is null) throw new PanelException("Спершу встановіть uMod на вкладці «Моди».");
        if (server.State != ServerState.Running) throw new PanelException("Права uMod можна змінювати, лише коли сервер працює. Запустіть його й зачекайте на завантаження світу.");
    }

    static (string Kind, string Name) Target(string? group, string? user)
    {
        if (user is null) { Safe(group, "Неприпустиме імʼя групи."); return ("group", group!); }
        if (!SteamId().IsMatch(user)) throw new PanelException("SteamID складається з 17 цифр і починається з 7656.");
        return ("user", user);
    }

    /// <summary>Лапка чи «\» дописали б до команди зайве, а «*» uMod розуміє як «усі».</summary>
    static void Safe(string? name, string error)
    {
        if (name is not { Length: > 0 and <= 100 } || name.Any(c => char.IsControl(c) || c is '"' or '\\' or '*' or ';')) throw new PanelException(error);
    }

    static void CheckTitle(string? title)
    {
        if (title is not { Length: <= 60 } || title.Any(c => char.IsControl(c) || c is '"' or '\\' or ';')) throw new PanelException("Назва групи має бути до 60 символів, без лапок, крапки з комою та знака \\.");
    }

    static bool Has(List<string> list, string value) => list.Contains(value, StringComparer.OrdinalIgnoreCase);
    static OxideGroup? Find(List<OxideGroup> groups, string name) => groups.Find(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    // ---- Файли uMod (protobuf) ----

    static List<OxideGroup> Groups(ServerInstance server)
    {
        var members = Users(server).SelectMany(u => u.Groups).CountBy(g => g, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        return Load(server, "oxide.groups.data", ParseGroups).Select(g => g with { Members = members.GetValueOrDefault(g.Name) }).ToList();
    }

    static List<OxideUser> Users(ServerInstance server) => Load(server, "oxide.users.data", ParseUsers);

    static List<T> Load<T>(ServerInstance server, string file, Func<byte[], List<T>> parse)
    {
        var path = Path.Combine(server.Dir, "oxide", "data", file);
        for (var attempt = 0; ; attempt++)
            try
            {
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var data = new MemoryStream();
                f.CopyTo(data);
                return parse(data.ToArray());
            }
            catch (FileNotFoundException) { return []; }
            catch (DirectoryNotFoundException) { return []; }
            // Сервер якраз переписує файл.
            catch (Exception e) when (e is IOException or InvalidDataException && attempt < 5) { Thread.Sleep(50); }
            catch (Exception e) when (e is IOException or InvalidDataException) { throw new PanelException("Не вдалося прочитати дані uMod. Спробуйте ще раз."); }
    }

    // Обидва файли: словник, де кожен запис це поле 1 із ключем (1) і значенням (2). protobuf-net нумерує поля класу за абеткою.

    public static List<OxideGroup> ParseGroups(byte[] data) => Entries(data, (name, fields) => new OxideGroup(name,
        Text(fields, 4), (int)(fields.FirstOrDefault(f => f.Number == 3).Value), Text(fields, 1), Texts(fields, 2), 0));

    public static List<OxideUser> ParseUsers(byte[] data) => Entries(data, (id, fields) => new OxideUser(id,
        Text(fields, 2) is "Unnamed" ? "" : Text(fields, 2), Texts(fields, 1), Texts(fields, 3)));

    static List<T> Entries<T>(byte[] data, Func<string, List<Field>, T> make) => Fields(data).Where(f => f.Number == 1).Select(entry =>
    {
        var pair = Fields(entry.Bytes);
        return make(Text(pair, 1), Fields(pair.FirstOrDefault(f => f.Number == 2).Bytes));
    }).ToList();

    readonly record struct Field(int Number, ulong Value, ReadOnlyMemory<byte> Bytes);
    static string Text(List<Field> fields, int number) => Encoding.UTF8.GetString(fields.FirstOrDefault(f => f.Number == number).Bytes.Span);
    static List<string> Texts(List<Field> fields, int number) => fields.Where(f => f.Number == number).Select(f => Encoding.UTF8.GetString(f.Bytes.Span)).ToList();

    static List<Field> Fields(ReadOnlyMemory<byte> data)
    {
        var result = new List<Field>();
        var at = 0;
        while (at < data.Length)
        {
            var tag = Varint();
            var number = (int)(tag >> 3);
            switch (tag & 7)
            {
                case 0: result.Add(new(number, Varint(), default)); break;
                case 1: Take(8); break;
                case 2: result.Add(new(number, 0, Take(Varint()))); break;
                case 5: Take(4); break;
                default: throw new InvalidDataException();
            }
        }
        return result;

        ReadOnlyMemory<byte> Take(ulong length)
        {
            if (length > (ulong)(data.Length - at)) throw new InvalidDataException();
            at += (int)length;
            return data.Slice(at - (int)length, (int)length);
        }

        ulong Varint()
        {
            ulong value = 0;
            for (var shift = 0; shift < 64; shift += 7)
            {
                var b = Take(1).Span[0];
                value |= (ulong)(b & 0x7f) << shift;
                if (b < 0x80) return value;
            }
            throw new InvalidDataException();
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,31}\z")] private static partial Regex NewName();
    [GeneratedRegex(@"^7656[0-9]{13}\z")] private static partial Regex SteamId();
}

public static class OxidePermissionsFeature
{
    record GroupBody(string? Name, string? Title, string? Parent);
    record ChangeBody(string? Group, string? User, string? Permission, bool On);

    public static IServiceCollection AddOxidePermissions(this IServiceCollection services) => services.AddSingleton<OxidePermissions>();

    public static RouteGroupBuilder MapOxidePermissions(this RouteGroupBuilder api)
    {
        const string root = "/servers/{id}/permissions";
        api.MapGet(root, (string id, ServerManager s, OxidePermissions p) => p.ReadAsync(s.Get(id)));
        api.MapGet(root + "/users", (string id, string? q, string? group, ServerManager s, OxidePermissions p) => p.UsersAsync(s.Get(id), q, group));
        api.MapPost(root + "/grant", (string id, ChangeBody b, ServerManager s, OxidePermissions p) => p.GrantAsync(s.Get(id), b.Group, b.User, b.Permission, b.On));
        api.MapPost(root + "/member", (string id, ChangeBody b, ServerManager s, OxidePermissions p) => p.MemberAsync(s.Get(id), b.Group, b.User, b.On));
        api.MapPost(root + "/groups", (string id, GroupBody b, ServerManager s, OxidePermissions p) => p.CreateGroupAsync(s.Get(id), b.Name, b.Title));
        api.MapPut(root + "/groups/{name}", (string id, string name, GroupBody b, ServerManager s, OxidePermissions p) => p.UpdateGroupAsync(s.Get(id), name, b.Title, b.Parent));
        api.MapDelete(root + "/groups/{name}", (string id, string name, ServerManager s, OxidePermissions p) => p.DeleteGroupAsync(s.Get(id), name));
        return api;
    }
}
