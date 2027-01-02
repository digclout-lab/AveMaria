using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using RustServerManager.Panel;
using Microsoft.Extensions.Configuration;

public partial class ServerTests
{
    /// <summary>GitHub з одним репозиторієм a/b.</summary>
    sealed class FakeGitHub : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Files = [];
        public bool BadDigest;
        public int Id = 1, Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var path = r.RequestUri!.AbsolutePath;
            if (path.StartsWith("/repos/")) Requests++;
            if (path == "/repos/a/b/releases/latest") return Task.FromResult(new HttpResponseMessage { Content = new StringContent(JsonSerializer.Serialize(new
            {
                tag_name = "v9.0.0", body = "", html_url = "https://github.com/a/b",
                assets = Files.Select(f => new { id = Id + f.Key.Length, name = f.Key, browser_download_url = "http://x/dl/" + f.Key,
                    digest = "sha256:" + (BadDigest ? "00" : Convert.ToHexStringLower(SHA256.HashData(f.Value))) })
            })) });
            return Task.FromResult(path.StartsWith("/dl/") ? new HttpResponseMessage { Content = new ByteArrayContent(Files[path[4..]]) } : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    HarmonyUpdates Mods(FakeGitHub gh) => new(new GitHubReleases(new HttpClient(gh), new ConfigurationBuilder().Build()),
        new ConfigStore(Path.Combine(_server.Dir, "store")));

    [Fact]
    public async Task Harmony_mod_from_github_is_installed_and_updated()
    {
        var gh = new FakeGitHub { Files = { ["Cool.dll"] = Dll("0Harmony"), ["RustServerManagerPRO-win-x64.zip"] = [1] } };
        var mods = Mods(gh);
        Assert.Equal("Cool", (await mods.InstallAsync(_server, "https://github.com/a/b/releases", null, default)).Name);
        Assert.False(Assert.Single(await mods.CheckAsync(_server, true, default)).Available);

        (gh.Files["Cool.dll"], gh.Id) = (Dll("0Harmony", 3), 100);
        var update = Assert.Single(await mods.CheckAsync(_server, true, default));
        Assert.True(update.Available);
        Assert.Equal("3.2.3.0", update.Version);
        await mods.UpdateAsync(_server, "Cool", default);
        Assert.Equal("3.2.3.0", Assert.Single(HarmonyMods.List(_server.Dir)).Version);

        // Старіший випуск не пропонуємо.
        (gh.Files["Cool.dll"], gh.Id) = (Dll("0Harmony", 2), 200);
        Assert.False(Assert.Single(await mods.CheckAsync(_server, true, default)).Available);
        await mods.SetSourceAsync(_server, "Cool", "", default);
        Assert.Empty(await mods.CheckAsync(_server, true, default));
    }

    [Fact]
    public async Task Harmony_mod_from_github_rejects_bad_input()
    {
        var gh = new FakeGitHub { Files = { ["One.dll"] = Dll("0Harmony"), ["Second.dll"] = Dll("0Harmony") } };
        var mods = Mods(gh);
        Assert.Equal(["One.dll", "Second.dll"], (await mods.InstallAsync(_server, "a/b", null, default)).Choices!);
        await Assert.ThrowsAsync<PanelException>(() => mods.InstallAsync(_server, "a/none", null, default));
        await Assert.ThrowsAsync<PanelException>(() => mods.InstallAsync(_server, "https://evil.com/a/b", null, default));
        await Assert.ThrowsAsync<PanelException>(() => mods.InstallAsync(_server, "a/b", "Other.dll", default));
        gh.BadDigest = true;
        await Assert.ThrowsAsync<PanelException>(() => mods.InstallAsync(_server, "a/b", "One.dll", default));
        Assert.Empty(HarmonyMods.List(_server.Dir));
    }

    [Fact]
    public async Task All_mods_of_a_release_need_one_github_request()
    {
        var gh = new FakeGitHub { Files = { ["One.dll"] = Dll("0Harmony"), ["Second.dll"] = Dll("0Harmony") } };
        var mods = Mods(gh);
        foreach (var file in (await mods.InstallAsync(_server, "a/b", null, default)).Choices!)
            await mods.InstallAsync(_server, "a/b", file, default, fresh: false);
        Assert.Equal(["One", "Second"], HarmonyMods.List(_server.Dir).Select(m => m.Name));
        Assert.Equal(1, gh.Requests);
        Assert.Equal(2, (await mods.CheckAsync(_server, true, default)).Length);
        Assert.Equal(2, gh.Requests);
    }

    [Fact]
    public void Panel_files_are_replaced_or_restored()
    {
        string D(string n) => Directory.CreateDirectory(Path.Combine(_server.Dir, "upd", n)).FullName;
        var (source, target) = (D("new"), D("app"));
        void Put(string dir, string file, string text) { var p = Path.Combine(dir, file); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); }
        string Get(string file) => File.ReadAllText(Path.Combine(target, file));
        foreach (var f in new[] { "a.dll", "appsettings.json", @"wwwroot\x.js" }) { Put(source, f, "new"); Put(target, f, "old"); }
        Put(source, "added.dll", "new");
        Put(target, @"data\keep", "old");

        // z.dll зайнято, тому все має повернутися.
        Put(source, "z.dll", "new"); Put(target, "z.dll", "old");
        using (File.Open(Path.Combine(target, "z.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Updater.Replace(source, target, D("b1")));
        Assert.Equal("oldoldold", Get("a.dll") + Get(@"wwwroot\x.js") + Get("z.dll"));
        Assert.False(File.Exists(Path.Combine(target, "added.dll")));

        Updater.Replace(source, target, D("b2"));
        Assert.Equal("newnewnewold", Get("a.dll") + Get("added.dll") + Get(@"wwwroot\x.js") + Get("appsettings.json"));
        Assert.Equal("old", Get(@"data\keep"));
    }
}
