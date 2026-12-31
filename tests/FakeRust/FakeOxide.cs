// Команди прав uMod: відповіді й файли даних такі самі, як у справжнього Oxide.Rust 2.0.8159.
using System.Text;
using System.Text.RegularExpressions;

static class FakeOxide
{
    class Group { public string Title = "", Parent = ""; public int Rank; public HashSet<string> Perms = new(StringComparer.OrdinalIgnoreCase); }
    class User { public string Name = "Unnamed"; public HashSet<string> Groups = new(StringComparer.OrdinalIgnoreCase), Perms = new(StringComparer.OrdinalIgnoreCase); }

    static readonly string[] Known = [.. "plugins load reload unload grant group revoke show usergroup".Split(' ').Select(p => "oxide." + p),
        "kits.use", "kits.admin", "kits.vip kit", "vanish.allow", "backpacks.use", "backpacks.size.6", "backpacks.size.12", .. Enumerable.Range(0, 600).Select(i => $"many.p{i}")];
    static readonly Dictionary<string, Group> Groups = new(StringComparer.OrdinalIgnoreCase)
        { ["default"] = new() { Title = "default", Perms = { "kits.use" } }, ["admin"] = new() { Title = "admin", Rank = 1, Perms = { "oldplugin.use" } } };
    static readonly Dictionary<string, User> Users = Enumerable.Range(1, 120).ToDictionary(i => $"{76561198000000000 + i}",
        i => new User { Name = i == 1 ? "Оленка" : $"Player{i}", Groups = { "default" } });

    public static string? Reply(string command)
    {
        var a = Regex.Matches(command, "\"([^\"]*)\"|(\\S+)").Select(m => m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value).ToArray();
        return a switch
        {
            ["oxide.show", "perms"] => "Permissions:\n" + string.Join(", ", Known),
            ["oxide.save"] => Save(),
            ["oxide.group", "add", var g, ..] => Groups.TryAdd(g, new() { Title = a.ElementAtOrDefault(3) ?? "", Rank = int.Parse(a.ElementAtOrDefault(4) ?? "0") }) ? $"Group '{g}' created" : $"Group '{g}' already exists",
            ["oxide.group", _, var g, ..] when !Groups.ContainsKey(g) => $"Group '{g}' doesn't exist",
            ["oxide.group", "remove", var g] => Remove(g),
            ["oxide.group", "set", var g, var title, var rank] => Do(() => (Groups[g].Title, Groups[g].Rank) = (title, int.Parse(rank)), $"Group '{g}' changed"),
            ["oxide.group", "parent", var g, var parent] => Do(() => Groups[g].Parent = parent, $"Group '{g}' parent changed to '{parent}'"),
            ["oxide.grant", _, _, var p] when !Known.Contains(p) => $"Permission '{p}' doesn't exist",
            [_, "group", var g, _] when !Groups.ContainsKey(g) => $"Group '{g}' doesn't exist",
            ["oxide.grant", "group", var g, var p] => Has(g, p) ? $"Group '{g}' already has permission '{p}'" : Do(() => Groups[g].Perms.Add(p), $"Group '{g}' granted permission '{p}'"),
            ["oxide.revoke", "group", var g, var p] => Do(() => Groups[g].Perms.Remove(p), $"Group '{g}' revoked permission '{p}'"),
            ["oxide.grant", "user", var u, var p] => Do(() => Get(u).Perms.Add(p), $"Player '{u}' granted permission '{p}'"),
            ["oxide.revoke", "user", var u, var p] => Do(() => Get(u).Perms.Remove(p), $"Player '{u}' revoked permission '{p}'"),
            ["oxide.usergroup", _, _, var g] when !Groups.ContainsKey(g) => $"Group '{g}' doesn't exist",
            ["oxide.usergroup", "add", var u, var g] => Do(() => Get(u).Groups.Add(g), $"Player '{u}' added to group: {g}"),
            ["oxide.usergroup", "remove", var u, var g] => Do(() => Get(u).Groups.Remove(g), $"Player '{u}' removed from group '{g}'"),
            _ => null
        };
    }

    static string Do(Action action, string reply) { action(); return reply; }
    static User Get(string id) => Users.TryGetValue(id, out var u) ? u : Users[id] = new();
    static bool Has(string group, string perm) => Groups.TryGetValue(group, out var g) && (g.Perms.Contains(perm) || Has(g.Parent, perm));

    static string Remove(string name)
    {
        Groups.Remove(name);
        foreach (var g in Groups.Values.Where(g => g.Parent == name)) g.Parent = "";
        foreach (var u in Users.Values) u.Groups.Remove(name);
        return $"Group '{name}' deleted";
    }

    static string Save()
    {
        var dir = Directory.CreateDirectory(Path.Combine("oxide", "data")).FullName;
        Write("oxide.groups.data", Groups.Select(g => (g.Key, Join([Text(1, g.Value.Parent), .. g.Value.Perms.Select(p => Text(2, p)), g.Value.Rank == 0 ? [] : [0x18, (byte)g.Value.Rank], Text(4, g.Value.Title)]))));
        Write("oxide.users.data", Users.Select(u => (u.Key, Join([.. u.Value.Groups.Select(g => Text(1, g)), Text(2, u.Value.Name), .. u.Value.Perms.Select(p => Text(3, p))]))));
        return "Saving Oxide data...";

        void Write(string file, IEnumerable<(string Key, byte[] Value)> entries) =>
            File.WriteAllBytes(Path.Combine(dir, file), Join([.. entries.Select(e => Bytes(1, Join([Text(1, e.Key), Bytes(2, e.Value)])))]));
    }

    static byte[] Join(byte[][] parts) => [.. parts.SelectMany(p => p)];
    static byte[] Text(int field, string value) => Bytes(field, Encoding.UTF8.GetBytes(value));
    static byte[] Bytes(int field, byte[] value)
    {
        List<byte> head = [(byte)(field << 3 | 2)];
        var n = value.Length;
        for (; n > 127; n >>= 7) head.Add((byte)(n & 127 | 128));
        return [.. head, (byte)n, .. value];
    }
}
