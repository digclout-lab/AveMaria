using System.Net;
using System.Text;
using RustServerManager.Panel;

public class CustomMapRulesTests
{
    static void Check(string? url, string level = "Procedural Map") => CustomMaps.Validate(new() { LevelUrl = url!, Level = level });

    [Theory]
    [InlineData("")] [InlineData("https://example.com/island.map")] [InlineData("HTTP://example.com:8080/a%20b.map?dl=1")]
    public void Accepts(string url) => Check(url);

    [Theory]
    [InlineData(null)] [InlineData("+quit")] [InlineData("-x")] [InlineData("ftp://a/b.map")] [InlineData("file:///C:/a.map")] [InlineData("https://a/b c.map")]
    [InlineData("https://a/b.map\"")] [InlineData("https://a/b\n.map")] [InlineData("https:///b.map")] [InlineData("https://a/")] [InlineData("https://a/.map")] [InlineData("https://a/get?id=5")]
    public void Rejects(string? url) => Assert.Throws<PanelException>(() => Check(url));

    [Fact] public void Needs_a_procedural_level() => Assert.Throws<PanelException>(() => Check("https://a.com/b.map", "CraggyIsland"));

    [Theory]
    [InlineData("https://a.com/x/island.map", "island")]
    [InlineData("https://a.com/my%20island.v2.map?dl=1", "my island.v2")]
    [InlineData("https://a.com/get?id=5&name=/drive-abc.map", "drive-abc")]
    public void Knows_the_world_name(string url, string name) => Assert.Equal(name, CustomMaps.WorldName(url));

    [Theory]
    [InlineData("https://www.dropbox.com/scl/fi/abc/island.map?rlkey=k1&dl=0", "https://www.dropbox.com/scl/fi/abc/island.map?rlkey=k1&dl=1")]
    [InlineData("https://dropbox.com/s/abc/island.map", "https://dropbox.com/s/abc/island.map?dl=1")]
    [InlineData("https://drive.google.com/file/d/1AbCdEfGhIjKlM_n/view?usp=sharing", "https://drive.usercontent.google.com/download?export=download&confirm=t&id=1AbCdEfGhIjKlM_n&name=/drive-1AbCdEfGhI.map")]
    [InlineData("https://drive.google.com/open?id=1AbCdEfGhIjKlM_n", "https://drive.usercontent.google.com/download?export=download&confirm=t&id=1AbCdEfGhIjKlM_n&name=/drive-1AbCdEfGhI.map")]
    [InlineData(" https://a.com/b.map ", "https://a.com/b.map")]
    public void Makes_links_direct(string link, string direct) { Assert.Equal(direct, CustomMaps.Direct(link)); Check(direct); }

    [Theory]
    [InlineData("127.0.0.1", true)] [InlineData("192.168.1.5", true)] [InlineData("172.20.0.1", true)] [InlineData("::1", true)] [InlineData("fd00::1", true)] [InlineData("::ffff:10.0.0.1", true)]
    [InlineData("172.32.0.1", false)] [InlineData("8.8.8.8", false)] [InlineData("2001:4860:4860::8888", false)]
    public void Knows_private_addresses(string address, bool expected) => Assert.Equal(expected, CustomMaps.IsPrivate(IPAddress.Parse(address)));
}

public sealed partial class ServerTests
{
    [Fact]
    public async Task Map_link_is_checked()
    {
        byte[] map = [10, 0, 0, 0, .. new byte[1000]];
        using var site = new HttpListener();
        var root = $"http://127.0.0.1:{_server.Config.Settings.AppPort}/";
        site.Prefixes.Add(root);
        site.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var c = await site.GetContextAsync();
                var body = c.Request.Url!.AbsolutePath switch
                {
                    "/island.map" => map,
                    "/page.map" => Encoding.UTF8.GetBytes("\n<!doctype html><html>"),
                    "/old.map" => [9, .. map[1..]],
                    "/zip.map" => Encoding.UTF8.GetBytes("PK\u0003\u0004aaaaaaaaaaaaaaaaaaa"),
                    "/slow.map" => null,
                    _ => []
                };
                if (body is null) continue;
                if (body.Length == 0) c.Response.StatusCode = 404;
                c.Response.ContentLength64 = body.Length;
                try { await c.Response.OutputStream.WriteAsync(body); c.Response.Close(); } catch (HttpListenerException) { }
            }
        });
        var maps = new CustomMaps { Limit = TimeSpan.FromSeconds(3) };
        async Task Fails(string link, string why) => Assert.Contains(why, (await Assert.ThrowsAsync<PanelException>(() => maps.CheckAsync(_server, link, default))).Message);

        var ok = await maps.CheckAsync(_server, root + "island.map", default);
        Assert.Equal(("island", 1004L), (ok.World, ok.Size));
        Assert.Contains("у вашій мережі", ok.Warnings.Single());
        await Fails(root + "page.map", "сторінка сайту");
        await Fails(root + "old.map", "старої версії");
        await Fails(root + "zip.map", "не карта Rust");
        await Fails(root + "none.map", "404");
        await Fails(root + "slow.map", "не відповів вчасно");
        await Fails("", "Вставте");

        // Той самий файл уже має збережений світ.
        Directory.CreateDirectory(Path.GetDirectoryName(_server.CfgPath)!);
        File.WriteAllText(Path.Combine(_server.Dir, "server", ServerInstance.Identity, "island.291.sav"), "");
        Assert.Contains("«island»", (await maps.CheckAsync(_server, root + "island.map", default)).Warnings[1]);
        _server.Update(c => c with { Settings = c.Settings with { LevelUrl = root + "island.map" } });
        Assert.Single((await maps.CheckAsync(_server, root + "island.map", default)).Warnings);
    }
}
