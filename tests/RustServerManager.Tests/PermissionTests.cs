using RustServerManager.Panel;

public sealed partial class ServerTests
{
    readonly OxidePermissions _rights = new(new PluginService(new HttpClient()));

    async Task RunWithOxide()
    {
        _server.Update(c => c with { OxideVersion = "2.0" });
        await Run();
    }

    [Fact]
    public async Task Permissions_need_umod_and_a_running_server()
    {
        Assert.Contains("uMod", (await Assert.ThrowsAsync<PanelException>(() => _rights.ReadAsync(_server))).Message);
        _server.Update(c => c with { OxideVersion = "2.0" });
        Assert.Contains("сервер працює", (await Assert.ThrowsAsync<PanelException>(() => _rights.ReadAsync(_server))).Message);
    }

    [Fact]
    public async Task Groups_are_created_changed_and_deleted()
    {
        await RunWithOxide();
        await _rights.CreateGroupAsync(_server, "vip", "Дуже VIP");
        await Assert.ThrowsAsync<PanelException>(() => _rights.CreateGroupAsync(_server, "VIP", ""));
        await _rights.UpdateGroupAsync(_server, "vip", "", "default");
        await _rights.UpdateGroupAsync(_server, "admin", "Адміни", "vip");
        var groups = (await _rights.ReadAsync(_server)).Groups;
        Assert.Equal(["default", "admin", "vip"], groups.Select(g => g.Name));
        Assert.Equal(("Адміни", 1, "vip"), (groups[1].Title, groups[1].Rank, groups[1].Parent)); // ранг не змінився
        Assert.Equal(("", "default", 0), (groups[2].Title, groups[2].Parent, groups[2].Members));
        Assert.Equal(120, groups[0].Members);

        await Assert.ThrowsAsync<PanelException>(() => _rights.UpdateGroupAsync(_server, "default", "default", "admin")); // коло
        await Assert.ThrowsAsync<PanelException>(() => _rights.UpdateGroupAsync(_server, "vip", "", "VIP"));
        await _rights.UpdateGroupAsync(_server, "admin", "Адміни", "");
        await _rights.DeleteGroupAsync(_server, "vip");
        await Assert.ThrowsAsync<PanelException>(() => _rights.DeleteGroupAsync(_server, "Admin"));
        groups = (await _rights.ReadAsync(_server)).Groups;
        Assert.Equal(2, groups.Count);
        Assert.Equal("", groups[1].Parent);
    }

    [Fact]
    public async Task Permissions_and_members_change_one_by_one()
    {
        await RunWithOxide();
        const string user = "76561198000000001", unknown = "76561198999999999";
        Assert.Contains("kits.vip kit", (await _rights.ReadAsync(_server)).Permissions);
        await _rights.GrantAsync(_server, "admin", null, "kits.vip kit", true);
        await _rights.GrantAsync(_server, null, user, "vanish.allow", true);
        await _rights.MemberAsync(_server, "admin", user, true);
        await _rights.MemberAsync(_server, "admin", unknown, true);
        var members = await _rights.UsersAsync(_server, "", "admin");
        Assert.Equal([unknown, user], members.Items.Select(u => u.Id));
        Assert.Equal(("Оленка", "vanish.allow"), (members.Items[1].Name, members.Items[1].Permissions.Single())); // дозволи групи окремо

        await _rights.GrantAsync(_server, null, user, "vanish.allow", false);
        await _rights.GrantAsync(_server, "admin", null, "oldplugin.use", false); // плагіна вже немає, але забрати дозвіл можна
        await _rights.MemberAsync(_server, "admin", user, false);
        Assert.Equal(unknown, (await _rights.UsersAsync(_server, null, "admin")).Items.Single().Id);
        Assert.Contains("nope", (await Assert.ThrowsAsync<PanelException>(() => _rights.GrantAsync(_server, "admin", null, "nope", true))).Message);

        var all = await _rights.UsersAsync(_server, "player", null);
        Assert.Equal((119, 50), (all.Total, all.Items.Count));
        Assert.Equal(user, (await _rights.UsersAsync(_server, "олен", null)).Items.Single().Id);
    }

    [Fact]
    public async Task Names_cannot_change_the_command()
    {
        await RunWithOxide();
        foreach (var bad in new[] { "a\" \"b", "*", "a\nquit", "a;quit", "a\\", "", null })
        {
            await Assert.ThrowsAsync<PanelException>(() => _rights.GrantAsync(_server, bad ?? "", null, "kits.use", true));
            await Assert.ThrowsAsync<PanelException>(() => _rights.GrantAsync(_server, "admin", null, bad, true));
            await Assert.ThrowsAsync<PanelException>(() => _rights.GrantAsync(_server, null, bad ?? "", "kits.use", true));
            await Assert.ThrowsAsync<PanelException>(() => _rights.MemberAsync(_server, bad, "76561198000000001", true));
            await Assert.ThrowsAsync<PanelException>(() => _rights.MemberAsync(_server, "admin", bad, true));
            await Assert.ThrowsAsync<PanelException>(() => _rights.CreateGroupAsync(_server, bad, ""));
            await Assert.ThrowsAsync<PanelException>(() => _rights.DeleteGroupAsync(_server, bad ?? ""));
            if (bad != "") await Assert.ThrowsAsync<PanelException>(() => _rights.UpdateGroupAsync(_server, "admin", bad == "*" ? null : bad, ""));
        }
    }
}

public class PermissionTests
{
    // Файли, які записав справжній сервер з Oxide.Rust 2.0.8159.
    [Fact]
    public void Reads_real_umod_files()
    {
        var groups = OxidePermissions.ParseGroups(Convert.FromHexString("0A230A0764656661756C7412180A00120B616C7068612E61646D696E220764656661756C740A140A0561646D696E120B0A001801220561646D696E0A1F0A0376697012180A0764656661756C741209616C7068612E757365180522000A200A0974776F20776F72647312130A00120D616C7068612E766970206B69742200"));
        Assert.Equal(["default", "admin", "vip", "two words"], groups.Select(g => g.Name));
        Assert.Equal(("default", "alpha.use", 5, ""), (groups[2].Parent, groups[2].Permissions.Single(), groups[2].Rank, groups[2].Title));
        var users = OxidePermissions.ParseUsers(Convert.FromHexString("0A2E0A11373635363131393830303030303030303112190A037669701207556E6E616D65641A09616C7068612E757365"));
        Assert.Equal(("76561198000000001", "", "vip", "alpha.use"), (users.Single().Id, users[0].Name, users[0].Groups.Single(), users[0].Permissions.Single()));
        Assert.Throws<InvalidDataException>(() => OxidePermissions.ParseUsers([0x0a, 0x2e, 0x0a]));
        Assert.Empty(OxidePermissions.ParseUsers([]));
    }

    [Fact]
    public void Reads_the_permission_list()
    {
        Assert.Equal(["a.use", "b.vip kit"], OxidePermissions.ParseList("Дозволи:\na.use, b.vip kit"));
        Assert.Empty(OxidePermissions.ParseList("Permissions:\n"));
        Assert.Throws<PanelException>(() => OxidePermissions.ParseList(""));
    }
}
