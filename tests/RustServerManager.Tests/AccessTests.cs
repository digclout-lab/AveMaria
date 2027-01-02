using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RustServerManager.Panel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

public sealed class UserStoreTests : IDisposable
{
    const string Password = "довгий-пароль-1";
    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly ConfigStore _store;
    readonly Origin _local = new(true, IPAddress.Loopback), _remote = new(false, IPAddress.Parse("192.168.1.50"));
    DateTime _now = DateTime.UtcNow;

    public UserStoreTests() => _store = new(_root);
    public void Dispose() => Directory.Delete(_root, true);
    string AuthPath => Path.Combine(_root, "auth.json");
    UserStore Open() => new(_store) { Now = () => _now };

    static async Task<string> Fails(Task task) => (await Assert.ThrowsAsync<PanelException>(() => task)).Message;

    [Fact]
    public async Task Old_single_password_becomes_admin()
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2("старий-8", salt, 600_000, HashAlgorithmName.SHA256, 32);
        File.WriteAllText(AuthPath, JsonSerializer.Serialize(new { Salt = salt, Hash = hash }));
        var user = await Open().VerifyAsync(null, "старий-8", _local);
        Assert.Equal(("admin", Roles.Admin), (user.Name, user.Role));
        Assert.NotNull(Open().Session("admin", user.Stamp)); // вхід переживає перезапуск панелі
        Open().Create("mod", Roles.Moderator, Password);
        Assert.Equal("admin", (await Open().VerifyAsync("admin", "старий-8", _local)).Name);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Users":[]}""")]
    public void Damaged_file_is_not_taken_for_a_new_panel(string text)
    {
        File.WriteAllText(AuthPath, text);
        Assert.Throws<InvalidDataException>(Open);
    }

    [Fact]
    public void Users_and_the_last_admin()
    {
        var s = Open();
        s.Setup("12345678");
        Assert.Throws<PanelException>(() => s.Setup("12345678"));
        Assert.Throws<PanelException>(() => s.Create("ADMIN", Roles.Moderator, Password));
        Assert.Throws<PanelException>(() => s.Create("mod", "root", Password));
        Assert.Throws<PanelException>(() => s.Create("mod", Roles.Moderator, "короткий"));
        foreach (var bad in new[] { "", "..", "a/b", "a b", "a\nb", new string('a', 33) }) Assert.Throws<PanelException>(() => s.Create(bad, Roles.Admin, Password));
        s.Create("Олена", Roles.Moderator, Password);
        Assert.Throws<PanelException>(() => s.Delete("admin"));
        Assert.Throws<PanelException>(() => s.SetRole("admin", Roles.Moderator));
        s.SetRole("Олена", Roles.Admin);
        s.Delete("admin");
        Assert.Equal("Олена", Assert.Single(Open().All).Name);
        Assert.DoesNotContain(Password, File.ReadAllText(AuthPath));
    }

    [Fact]
    public void Password_role_and_signout_end_sessions()
    {
        var s = Open();
        s.Setup("12345678");
        foreach (var change in new Action[] { () => s.SetPassword("mod", Password), () => s.SetRole("mod", Roles.Admin), () => s.SignOutEverywhere("mod"), () => s.Delete("mod") })
        {
            if (s.Find("mod") is null) s.Create("mod", Roles.Moderator, Password);
            var before = s.Find("mod")!;
            var revoked = s.Revoked(before);
            Assert.False(revoked.IsCancellationRequested);
            change();
            Assert.Null(s.Session("mod", before.Stamp));
            Assert.True(SpinWait.SpinUntil(() => revoked.IsCancellationRequested, 5000));
            Assert.True(s.Revoked(before).IsCancellationRequested);
        }
        Assert.Null(s.Session("admin", null));
    }

    [Fact]
    public async Task Strangers_cannot_lock_the_owner_out()
    {
        var s = Open();
        s.Setup(Password);
        for (var i = 0; i < 5; i++) Assert.Contains("Неправильне", await Fails(s.VerifyAsync("admin", "не той пароль!", _remote)));
        Assert.Contains("Забагато", await Fails(s.VerifyAsync("admin", Password, _remote)));
        Assert.Contains("Забагато", await Fails(s.VerifyAsync("admin", Password, new(false, IPAddress.Parse("::ffff:192.168.1.50")))));
        await s.VerifyAsync(null, Password, _local);
        // З інших адрес теж не можна підбирати без кінця.
        for (var i = 5; i < 20; i++) await Fails(s.VerifyAsync("admin", "не той пароль!", new(false, IPAddress.Parse($"10.0.0.{i}"))));
        Assert.Contains("Забагато", await Fails(s.VerifyAsync("Admin", Password, new(false, IPAddress.Parse("10.0.1.1")))));
        await s.VerifyAsync("admin", Password, _local);
        _now = _now.AddMinutes(16);
        await s.VerifyAsync("admin", Password, _remote);
    }

    [Fact]
    public async Task Own_login_does_not_reset_the_address_counter()
    {
        var s = Open();
        s.Setup(Password);
        s.Create("mod", Roles.Moderator, Password);
        for (var i = 0; i < 5; i++)
        {
            await s.VerifyAsync("mod", Password, _remote);
            await Fails(s.VerifyAsync("admin", "не той пароль!", _remote));
        }
        Assert.Contains("Забагато", await Fails(s.VerifyAsync("mod", Password, _remote)));
    }

    [Fact]
    public async Task Remote_login_needs_a_name_and_a_long_password()
    {
        var s = Open();
        s.Setup("12345678");
        await s.VerifyAsync("", "12345678", _local);
        Assert.Contains("12 символів", await Fails(s.VerifyAsync("admin", "12345678", _remote)));
        s.SetPassword("admin", Password);
        Assert.Contains("імʼя", await Fails(s.VerifyAsync("", Password, _remote)));
        await Fails(s.VerifyAsync(Password, Password, _remote)); // пароль у полі імені не має потрапити в журнал
        Assert.DoesNotContain(s.Logins, l => l.Name == Password);
        s.Create("mod", Roles.Moderator, Password);
        Assert.Contains("імʼя", await Fails(s.VerifyAsync("", Password, _local)));
    }
}

/// <summary>Справжня панель на випадкових портах. Порт для інших пристроїв тут відкрито лише на 127.0.0.1, щоб не питав брандмауер.</summary>
public sealed class PanelFixture : IAsyncLifetime
{
    public const string Password = "admin-пароль-42", ModeratorPassword = "moder-пароль-42";
    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    Thread? _thread;
    public IHost Host { get; private set; } = null!;
    public int Port { get; } = FreePort();
    public int RemotePort { get; } = FreePort();
    public string Local => $"http://localhost:{Port}";
    public string Remote => $"https://127.0.0.1:{RemotePort}";

    public static int FreePort() { using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }

    sealed class Watcher(Action<IHost> built) : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(DiagnosticListener l) { if (l.Name == "Microsoft.Extensions.Hosting") l.Subscribe(this); }
        public void OnNext(KeyValuePair<string, object?> e) { if (e.Key == "HostBuilt") built((IHost)e.Value!); }
        public void OnCompleted() { }
        public void OnError(Exception e) { }
    }

    public async Task InitializeAsync()
    {
        var ready = new TaskCompletionSource<IHost>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var _ = DiagnosticListener.AllListeners.Subscribe(new Watcher(h => ready.TrySetResult(h)));
        string[] args = ["--Port", $"{Port}", "--DataDir", _root, "--OpenBrowser", "false", "--Tray", "false", "--RemoteBind", "127.0.0.1"];
        _thread = new Thread(() =>
        {
            try { typeof(ServerManager).Assembly.EntryPoint!.Invoke(null, [args]); }
            catch (Exception e) { ready.TrySetException(e); }
        }) { IsBackground = true };
        _thread.Start();
        Host = await ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var started = new TaskCompletionSource();
        Host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() => started.TrySetResult());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        using var admin = Client();
        await Ok(admin.PostAsJsonAsync("/api/setup", new { password = Password }));
        await Ok(admin.PostAsJsonAsync("/api/access/users", new { name = "mod", role = "moderator", password = ModeratorPassword }));
        await Ok(admin.PutAsJsonAsync("/api/access/remote", new { enabled = true, port = RemotePort, names = new[] { "pc.example.ts.net" } }));
    }

    public async Task DisposeAsync()
    {
        await Host.StopAsync();
        _thread!.Join(10000);
        for (var i = 0; ; i++)
            try { Directory.Delete(_root, true); break; }
            catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
    }

    public HttpClient Client(bool remote = false)
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            CookieContainer = new(), AllowAutoRedirect = false,
            SslOptions = new() { RemoteCertificateValidationCallback = (_, _, _, _) => true }
        }) { BaseAddress = new(remote ? Remote : Local), Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.Add("X-Panel", "1");
        return client;
    }

    public async Task<HttpClient> SignedIn(string name, string password, bool remote = false)
    {
        var client = Client(remote);
        await Ok(client.PostAsJsonAsync("/api/login", new { name, password }));
        return client;
    }

    public static async Task<HttpResponseMessage> Ok(Task<HttpResponseMessage> request)
    {
        var r = await request;
        Assert.True(r.IsSuccessStatusCode, $"{r.RequestMessage!.RequestUri}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return r;
    }
}

public sealed class AccessTests(PanelFixture panel) : IClassFixture<PanelFixture>
{
    static readonly string[] Public = ["GET /api/session", "POST /api/setup", "POST /api/login", "POST /api/logout"];

    static async Task<HttpStatusCode> Status(HttpClient c, string method, string path)
    {
        using var m = new HttpRequestMessage(new(method), path);
        if (method != "GET") m.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var r = await c.SendAsync(m, HttpCompletionOption.ResponseHeadersRead);
        return r.StatusCode;
    }

    static async Task<JsonElement> Json(HttpClient c, string path) => (await c.GetFromJsonAsync<JsonElement>(path));

    /// <summary>Перебирає всі запити панелі, зокрема ті, що зʼявляться пізніше.</summary>
    [Fact]
    public async Task Every_unmarked_endpoint_is_for_admins_only()
    {
        using var nobody = panel.Client();
        using var moderator = await panel.SignedIn("mod", PanelFixture.ModeratorPassword);
        var endpoints = panel.Host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.True(endpoints.Count > 40, $"{endpoints.Count}");
        var open = new List<string>();
        foreach (var e in endpoints)
        {
            var path = "/" + Regex.Replace(e.RoutePattern.RawText!.Trim('/'), @"\{[^}]*\}", "1");
            foreach (var method in e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
            {
                if (e.Metadata.GetMetadata<IAllowAnonymous>() is not null) { open.Add($"{method} {path}"); continue; }
                Assert.True(await Status(nobody, method, path) == HttpStatusCode.Unauthorized, $"{method} {path} без входу");
                if (e.Metadata.GetMetadata<ModeratorAllowed>() is not null) continue;
                Assert.True(await Status(moderator, method, path) == HttpStatusCode.Forbidden, $"{method} {path} модератору");
            }
        }
        Assert.Equal(Public.Order(), open.Order());
        Assert.Equal(HttpStatusCode.Forbidden, await Status(moderator, "GET", "/api/no-such-thing"));
    }

    [Fact]
    public async Task Moderator_gets_what_is_needed_and_nothing_more()
    {
        using var moderator = await panel.SignedIn("mod", PanelFixture.ModeratorPassword);
        var server = panel.Host.Services.GetRequiredService<ServerManager>().Create(
            new() { Name = "Тест", GamePort = 41000, QueryPort = 41001, RconPort = 41002, AppPort = 41003, Cores = [0], MemoryMb = 2048, LevelUrl = "https://example.com/island.map?token=secret" });
        var shown = (await Json(moderator, "/api/overview")).GetProperty("servers").EnumerateArray().Single();
        Assert.Equal(["cores", "gamePort", "maxPlayers", "memoryMb", "name"], shown.GetProperty("settings").EnumerateObject().Select(p => p.Name).Order());
        Assert.False(shown.TryGetProperty("dir", out _));
        Assert.Equal(HttpStatusCode.OK, await Status(moderator, "GET", $"/api/servers/{server.Config.Id}/console"));
        // Сервер не встановлено, тож дія дійшла до нього й отримала звичайну відмову, а не 403.
        Assert.Equal(HttpStatusCode.BadRequest, await Status(moderator, "POST", $"/api/servers/{server.Config.Id}/start"));
        var session = await Json(moderator, "/api/session");
        Assert.Equal(("mod", "moderator"), (session.GetProperty("name").GetString(), session.GetProperty("role").GetString()));
    }

    [Fact]
    public async Task Session_ends_everywhere_when_the_password_changes()
    {
        using var admin = await panel.SignedIn("admin", PanelFixture.Password);
        await PanelFixture.Ok(admin.PostAsJsonAsync("/api/access/users", new { name = "second", role = "admin", password = PanelFixture.Password }));
        using var here = await panel.SignedIn("second", PanelFixture.Password);
        using var phone = await panel.SignedIn("second", PanelFixture.Password, remote: true);
        var id = panel.Host.Services.GetRequiredService<ServerManager>().Create(
            new() { Name = "Консоль", GamePort = 42000, QueryPort = 42001, RconPort = 42002, AppPort = 42003, Cores = [0], MemoryMb = 2048 }).Config.Id;
        using var console = await phone.GetAsync($"/api/servers/{id}/console", HttpCompletionOption.ResponseHeadersRead);
        var reading = (await console.Content.ReadAsStreamAsync()).ReadAsync(new byte[10]).AsTask();

        Assert.Equal(HttpStatusCode.BadRequest, (await here.PostAsJsonAsync("/api/account/password", new { current = "не той пароль!", password = "новий-пароль-42" })).StatusCode);
        await PanelFixture.Ok(here.PostAsJsonAsync("/api/account/password", new { current = PanelFixture.Password, password = "новий-пароль-42" }));
        Assert.Equal(HttpStatusCode.OK, await Status(here, "GET", "/api/overview"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(phone, "GET", "/api/overview"));
        await Assert.ThrowsAnyAsync<IOException>(() => reading.WaitAsync(TimeSpan.FromSeconds(10))); // відкрита консоль теж обривається
        await PanelFixture.Ok(admin.DeleteAsync("/api/access/users/second"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status(here, "GET", "/api/overview"));
    }

    [Theory]
    [InlineData(false, "localhost", true)]
    [InlineData(false, "127.0.0.1", true)]
    [InlineData(false, "evil.example", false)]
    [InlineData(false, "192.168.1.5", false)]
    [InlineData(false, "pc.example.ts.net", false)]
    [InlineData(true, "192.168.1.5", true)]
    [InlineData(true, "PC.example.ts.net", true)]
    [InlineData(true, "evil.example", false)]
    [InlineData(true, "pc.example.ts.net.evil.example", false)]
    public async Task Host_names(bool remote, string host, bool allowed)
    {
        using var c = panel.Client(remote);
        foreach (var path in new[] { "/api/session", "/" })
        {
            using var m = new HttpRequestMessage(HttpMethod.Get, path) { Headers = { Host = host } };
            using var r = await c.SendAsync(m);
            Assert.Equal(allowed, r.StatusCode != HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Remote_port_speaks_https_and_is_never_local()
    {
        using (var plain = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
            await Assert.ThrowsAnyAsync<HttpRequestException>(() => plain.GetAsync($"http://127.0.0.1:{panel.RemotePort}/api/session"));
        using var admin = panel.Client(remote: true);
        var login = await PanelFixture.Ok(admin.PostAsJsonAsync("/api/login", new { name = "admin", password = PanelFixture.Password }));
        var cookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-rsmpro=", cookie);
        foreach (var part in new[] { "secure", "httponly", "samesite=strict" }) Assert.Contains(part, cookie);
        Assert.False(login.Headers.Contains("Strict-Transport-Security"));
        Assert.False((await Json(admin, "/api/access")).GetProperty("local").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, await Status(admin, "GET", "/api/overview"));
        foreach (var r in new[] { await admin.PutAsJsonAsync("/api/access/remote", new { enabled = false, port = panel.RemotePort }), await admin.PostAsJsonAsync("/api/access/certificate", new { }) })
            Assert.Contains("лише на ПК", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        using var nobody = panel.Client(remote: true);
        Assert.Contains("лише на ПК", (await (await nobody.PostAsJsonAsync("/api/setup", new { password = "чужий-пароль-42" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        nobody.DefaultRequestHeaders.Remove("X-Panel");
        Assert.Equal(HttpStatusCode.Forbidden, await Status(nobody, "POST", "/api/login"));
    }

    [Fact]
    public async Task Requests_through_a_proxy_are_not_local()
    {
        using var c = panel.Client();
        c.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.7");
        Assert.False((await Json(c, "/api/session")).GetProperty("local").GetBoolean());
    }

    async Task<X509Certificate2> Served()
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, panel.RemotePort);
        using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync("127.0.0.1");
        return X509CertificateLoader.LoadCertificate(ssl.RemoteCertificate!.Export(X509ContentType.Cert));
    }

    [Fact]
    public async Task Certificate_names_fingerprint_and_replacement()
    {
        using var admin = await panel.SignedIn("admin", PanelFixture.Password);
        async Task<string> Shown() => (await Json(admin, "/api/access")).GetProperty("remote").GetProperty("certificate").GetProperty("fingerprint").GetString()!;
        async Task Expect(string fingerprint)
        {
            for (var i = 0; ; i++)
                try { Assert.Equal(fingerprint, (await Served()).GetCertHashString(HashAlgorithmName.SHA256)); return; }
                catch (Exception) when (i < 100) { await Task.Delay(100); }
        }
        var first = await Served();
        Assert.Equal(await Shown(), first.GetCertHashString(HashAlgorithmName.SHA256));
        Assert.True(first.MatchesHostname("pc.example.ts.net") && first.MatchesHostname("127.0.0.1") && first.MatchesHostname("localhost"));

        using var key = RSA.Create(2048);
        using var own = new CertificateRequest("CN=own.example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(9));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/access/certificate", new { pfx = own.Export(X509ContentType.Pfx, "пароль"), password = "інший" })).StatusCode);
        await PanelFixture.Ok(admin.PostAsJsonAsync("/api/access/certificate", new { pfx = own.Export(X509ContentType.Pfx, "пароль"), password = "пароль" }));
        Assert.Equal(own.GetCertHashString(HashAlgorithmName.SHA256), await Shown());
        await Expect(await Shown());
        await PanelFixture.Ok(admin.PostAsJsonAsync("/api/access/certificate", new { }));
        Assert.NotEqual(first.GetCertHashString(HashAlgorithmName.SHA256), await Shown());
        await Expect(await Shown());
    }

    [Fact]
    public async Task Bad_ports_are_refused_and_switching_off_closes_the_port()
    {
        using var admin = await panel.SignedIn("admin", PanelFixture.Password);
        foreach (var port in new[] { 80, 70000, panel.Port })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/access/remote", new { enabled = false, port })).StatusCode);
        await PanelFixture.Ok(admin.PutAsJsonAsync("/api/access/remote", new { enabled = false, port = panel.RemotePort }));
        await Closed();
        using (var busy = new TcpListener(IPAddress.Loopback, 0))
        {
            busy.Start();
            var r = await admin.PutAsJsonAsync("/api/access/remote", new { enabled = true, port = ((IPEndPoint)busy.LocalEndpoint).Port });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.False((await Json(admin, "/api/access")).GetProperty("remote").GetProperty("enabled").GetBoolean());
        }
        await PanelFixture.Ok(admin.PutAsJsonAsync("/api/access/remote", new { enabled = true, port = panel.RemotePort, names = new[] { "pc.example.ts.net" } }));
        Assert.True((await Json(admin, "/api/access")).GetProperty("remote").GetProperty("listening").GetBoolean());

        async Task Closed()
        {
            for (var i = 0; i < 100; i++)
                try { using var t = new TcpClient(); await t.ConnectAsync(IPAddress.Loopback, panel.RemotePort); await Task.Delay(100); }
                catch (SocketException) { return; }
            Assert.Fail("Порт лишився відкритим");
        }
    }
}
