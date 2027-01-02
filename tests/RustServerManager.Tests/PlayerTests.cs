using RustServerManager.Panel;

public partial class ServerTests
{
    const string Someone = "76561190000000001", Online = "76561190000000101", Nasty = "76561190000000102";
    string Cfg(string file) => Path.Combine(Path.GetDirectoryName(_server.CfgPath)!, file);
    void WriteCfg(string file, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_server.CfgPath)!);
        File.WriteAllLines(Cfg(file), lines);
    }

    [Theory]
    [InlineData("a\"; quit\n\"", "a'; quit'")]
    [InlineData("кінець\\", "кінець/")]
    [InlineData(null, "")]
    public void Foreign_text_cannot_leave_quotes(string? text, string clean) => Assert.Equal(clean, Players.Clean(text));

    [Fact]
    public void Long_text_is_not_cut_inside_an_emoji() => Assert.Equal(new string('a', 199), Players.Clean(new string('a', 199) + "😀"));

    [Fact]
    public async Task Stopped_server_edits_files_and_keeps_other_lines()
    {
        WriteCfg("bans.cfg", "# мій коментар", "banid 76561190000000009 \"Дід \\\"Мороз\\\"\" \"чит\" -1", "banid 76561190000000008 \"старий\" \"x\" 1000", "banid 76561190000000007 \"слід\\\" \"r\" -1");
        WriteCfg("users.cfg", $"skipqueueid {Someone} \"x\" \"y\"", "ownerid 76561190000000005 \"Адмін\" \"no reason\"");

        var view = await Players.ReadAsync(_server);
        Assert.Null(view.Online);
        Assert.Equal(["76561190000000009", "76561190000000007"], view.Bans.Select(b => b.SteamId)); // строк другого минув
        Assert.Equal(new PlayerBan("76561190000000009", "Дід \"Мороз\"", "чит", null), view.Bans[0]);
        Assert.Equal([new StaffMember("76561190000000005", "Адмін", "owner")], view.Staff);

        await Players.BanAsync(_server, Someone, "Хтось\"\nownerid 76561190000000006 \"", "", 2);
        view = await Players.ReadAsync(_server);
        var ban = view.Bans.Single(b => b.SteamId == Someone);
        Assert.Equal("Хтось'ownerid 76561190000000006 '", ban.Name);
        Assert.InRange(ban.Expires!.Value - DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 7100, 7200);
        Assert.Single(view.Staff);
        Assert.DoesNotContain(Someone, File.ReadAllText(Cfg("users.cfg")));

        await Assert.ThrowsAsync<PanelException>(() => Players.BanAsync(_server, Someone, "", "", null)); // уже є
        await Assert.ThrowsAsync<PanelException>(() => Players.SetRoleAsync(_server, Someone, "", "owner")); // права зняли б бан
        await Assert.ThrowsAsync<PanelException>(() => Players.BanAsync(_server, "76561190000000005", "", "", null)); // бан забрав би права
        await Players.UnbanAsync(_server, Someone);
        Assert.StartsWith("# мій коментар", File.ReadAllText(Cfg("bans.cfg")));
        Assert.DoesNotContain(Someone, File.ReadAllText(Cfg("bans.cfg")));

        await Players.SetRoleAsync(_server, "76561190000000005", null, "moderator");
        Assert.Equal([new StaffMember("76561190000000005", "Адмін", "moderator")], (await Players.ReadAsync(_server)).Staff);
        await Players.SetRoleAsync(_server, "76561190000000005", null, null);
        Assert.Empty((await Players.ReadAsync(_server)).Staff);
        Assert.Equal(ServerState.Stopped, _server.State);
    }

    [Theory]
    [InlineData("76561190000000001; quit")]
    [InlineData("76561190000000001\n")]
    [InlineData("12345")]
    [InlineData("Олена")]
    public async Task Only_a_steam_id_is_accepted(string id)
    {
        await Assert.ThrowsAsync<PanelException>(() => Players.KickAsync(_server, id, ""));
        await Assert.ThrowsAsync<PanelException>(() => Players.BanAsync(_server, id, "", "", null));
        await Assert.ThrowsAsync<PanelException>(() => Players.UnbanAsync(_server, id));
        await Assert.ThrowsAsync<PanelException>(() => Players.SetRoleAsync(_server, id, "", "owner"));
    }

    [Fact]
    public async Task Running_server_kicks_bans_and_saves()
    {
        await Run();
        var view = await Players.ReadAsync(_server);
        Assert.Equal(3, view.Online!.Length);
        Assert.Equal("76561190000000201", view.Online.Single(p => p.SteamId == Nasty).Owner);
        Assert.Equal("203.0.113.7:50123", await Players.AddressAsync(_server, Online));

        // Такого гравця немає, але чуже імʼя починається з його SteamID.
        await Assert.ThrowsAsync<PanelException>(() => Players.KickAsync(_server, "76561190000000104", "x"));
        await Players.KickAsync(_server, Online, "спам \"; quit");
        Assert.Equal(2, (await Players.ReadAsync(_server)).Online!.Length);

        await Players.SetRoleAsync(_server, "76561190000000201", "Власник", "owner");
        await Assert.ThrowsAsync<PanelException>(() => Players.BanAsync(_server, Nasty, null, "", null)); // разом із ним гра заблокувала б адміністратора
        await Players.SetRoleAsync(_server, "76561190000000201", null, null);

        await Players.BanAsync(_server, Nasty, "інше імʼя", "EAC", 24);
        view = await Players.ReadAsync(_server);
        Assert.Equal("<img src=x onerror=alert(1)>'; quit/", Assert.Single(view.Bans).Name);
        Assert.Contains(Nasty, File.ReadAllText(Cfg("bans.cfg")));
        Assert.Equal(["76561190000000103"], view.Online!.Select(p => p.SteamId));

        await Players.SayAsync(_server, "Рестарт о \"5\"\nранку");
        var chat = await Players.ChatAsync(_server);
        Assert.Equal(["Привіт усім! <b>жирний</b>", "Рестарт о \"5\"ранку"], chat.Select(c => c.Text)); // чат команди приватний

        await _server.StopAsync();
        Assert.Equal(Nasty, Assert.Single((await Players.ReadAsync(_server)).Bans).SteamId);
        await Players.UnbanAsync(_server, Nasty);
        Assert.Empty((await Players.ReadAsync(_server)).Bans);
    }
}
