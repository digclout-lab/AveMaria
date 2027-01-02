using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace RustServerManager.Panel;

/// <summary>Позначає запит, дозволений модератору. Без позначки запит лише для адміністратора.</summary>
public sealed class ModeratorAllowed;

public static class ModeratorExtensions
{
    public static T AllowModerator<T>(this T builder) where T : IEndpointConventionBuilder => builder.WithMetadata(new ModeratorAllowed());
}

public record RemoteSettings
{
    public bool Enabled { get; init; }
    public int Port { get; init; } = 5443;
    /// <summary>Імена, за якими відкривають панель, крім назви цього ПК: наприклад, імʼя в мережі Tailscale.</summary>
    public string[] Names { get; init; } = [];
    public bool OwnCertificate { get; init; }
}

/// <summary>
/// Доступ з інших пристроїв: окремий порт, лише HTTPS. Порт панелі (http) чує тільки цей ПК.
/// Kestrel перечитує адреси з налаштувань сам, тому зміни діють без перезапуску панелі.
/// </summary>
public sealed partial class RemoteAccess
{
    const string EndpointName = "Remote";

    /// <summary>Джерело налаштувань Kestrel, яке змінює лише цей клас.</summary>
    sealed class Endpoints : ConfigurationProvider, IConfigurationSource
    {
        int _version;
        public IConfigurationProvider Build(IConfigurationBuilder builder) => this;
        public void Set(string? url)
        {
            Data = url is null ? new Dictionary<string, string?>() : new Dictionary<string, string?>
            {
                [$"Endpoints:{EndpointName}:Url"] = url,
                [$"Endpoints:{EndpointName}:Protocols"] = "Http1AndHttp2",
                // Нове значення змушує Kestrel відкрити порт заново, вже з новим сертифікатом.
                [$"Endpoints:{EndpointName}:Version"] = $"{++_version}"
            };
            OnReload();
        }
    }

    readonly Endpoints _endpoints = new();
    readonly IConfigurationRoot _config;
    readonly IDataProtector _protector;
    readonly ServerManager _servers;
    readonly ILogger<RemoteAccess> _logger;
    readonly string _path, _certificatePath, _bind;
    readonly string[] _localHosts;
    readonly int _localPort;
    readonly SemaphoreSlim _gate = new(1, 1);
    volatile X509Certificate2Collection? _certificate; // перший: із ключем, далі проміжні
    int _listening; // порт, який зараз відкрито

    public RemoteSettings Settings { get; private set; } = new();
    public string? Error { get; private set; }

    public RemoteAccess(int localPort, ConfigStore store, IConfiguration config, IDataProtectionProvider protection, ServerManager servers, ILogger<RemoteAccess> logger)
    {
        (_localPort, _servers, _logger) = (localPort, servers, logger);
        _path = Path.Combine(store.Root, "remote.json");
        _certificatePath = Path.Combine(store.Root, "remote-certificate.bin");
        _protector = protection.CreateProtector("remote-certificate"); // ключі захисту зашифровано DPAPI
        _bind = config["RemoteBind"] ?? "*";
        // Зірочка вимкнула б захист від підміни DNS.
        _localHosts = (config["AllowedHosts"] ?? "localhost;127.0.0.1").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(h => h != "*").ToArray();
        _config = new ConfigurationBuilder().Add(_endpoints).Build();
        try { if (File.Exists(_path)) Settings = JsonSerializer.Deserialize<RemoteSettings>(File.ReadAllText(_path)) ?? new(); }
        catch (JsonException e) { logger.LogError(e, "remote.json"); } // лишається вимкнено
    }

    // ---- Порт ----

    public void Configure(KestrelServerOptions kestrel)
    {
        // Без цього Kestrel спершу взяв би сертифікат розробника, якщо він є на ПК.
        kestrel.ConfigureHttpsDefaults(https =>
        {
            var certificate = _certificate ?? throw new InvalidOperationException("No certificate");
            https.ServerCertificate = certificate[0];
            https.ServerCertificateChain = certificate.Count > 1 ? new(certificate.Skip(1).ToArray()) : null;
            https.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
        });
        kestrel.Configure(_config, reloadOnChange: true);
    }

    /// <summary>Після запуску панелі. Помилка тут не має заважати локальній панелі.</summary>
    public async Task StartAsync()
    {
        if (!Settings.Enabled) return;
        await _gate.WaitAsync();
        try { await OpenAsync(); }
        catch (Exception e) { Error = e is PanelException ? e.Message : "Не вдалося відкрити порт. Подробиці у файлі panel.log."; _logger.LogError(e, "Remote access"); }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(RemoteSettings wanted)
    {
        await _gate.WaitAsync();
        try
        {
            var next = wanted with { Names = Names(wanted.Names), OwnCertificate = Settings.OwnCertificate };
            if (next.Port is < 1024 or > 65535) throw new PanelException("Порт має бути від 1024 до 65535.");
            if (next.Port == _localPort) throw new PanelException("Цей порт уже використовує сама панель.");
            if (_servers.All.FirstOrDefault(s => Rules.Ports(s.Config.Settings).Any(p => p.Port == next.Port)) is { } server)
                throw new PanelException($"Цей порт уже зайнятий сервером «{server.Config.Settings.Name}».");
            var old = Settings;
            var renamed = !next.Names.SequenceEqual(old.Names);
            Settings = next;
            try
            {
                if (renamed && !next.OwnCertificate) { _certificate = null; File.Delete(_certificatePath); }
                if (next.Enabled) await OpenAsync(); else Close();
            }
            catch
            {
                // Невдале ввімкнення не лишає порт наполовину відкритим.
                Settings = old with { Enabled = false };
                Close();
                Save();
                throw;
            }
            Save();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Власний сертифікат із файлу .pfx або, без файлу, новий самопідписаний.</summary>
    public async Task SetCertificateAsync(byte[]? pfx, string? password)
    {
        await _gate.WaitAsync();
        try
        {
            Store(pfx is null ? CreateCertificate(Settings.Names) : Import(pfx, password));
            Settings = Settings with { OwnCertificate = pfx is not null };
            Save();
            if (Settings.Enabled) await OpenAsync();
        }
        finally { _gate.Release(); }
    }

    void Save()
    {
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(Settings));
        File.Move(_path + ".tmp", _path, true);
    }

    void Close() { Error = null; _listening = 0; _endpoints.Set(null); }

    async Task OpenAsync()
    {
        Error = null;
        if (Certificate() is not { } c || (!Settings.OwnCertificate && c[0].NotAfter < DateTime.Now.AddDays(30)))
            Store(CreateCertificate(Settings.Names));
        var port = Settings.Port;
        if (_listening != port && Busy(port)) throw new PanelException($"Порт {port} уже зайнятий іншою програмою. Виберіть інший.");
        _endpoints.Set($"https://{_bind}:{port}");
        // Kestrel не повідомляє про результат: спершу до 5 секунд закриває старі зʼєднання, потім відкриває порт.
        for (var i = 0; i < 100; i++)
        {
            await Task.Delay(100);
            if (Busy(port)) { _listening = port; return; }
        }
        _listening = 0;
        throw new PanelException("Не вдалося відкрити порт. Подробиці у файлі panel.log.");
    }

    static bool Busy(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);

    static string[] Names(string[]? names)
    {
        var result = (names ?? []).Select(n => (n ?? "").Trim().ToLowerInvariant()).Where(n => n != "").Distinct().ToArray();
        if (result.Length > 10) throw new PanelException("Забагато імен: не більше 10.");
        foreach (var n in result)
            if (!DnsName().IsMatch(n)) throw new PanelException($"Неправильне імʼя: {n}. Потрібне лише імʼя, без https:// і порту.");
        return result;
    }

    [GeneratedRegex(@"^(?=.{1,253}\z)[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)*\z")]
    private static partial Regex DnsName();

    // ---- Сертифікат ----

    X509Certificate2Collection? Certificate()
    {
        if (_certificate is not null || !File.Exists(_certificatePath)) return _certificate;
        try { return _certificate = Read(_protector.Unprotect(File.ReadAllBytes(_certificatePath)), null, X509KeyStorageFlags.DefaultKeySet); }
        catch (Exception e) when (e is CryptographicException or PanelException)
        {
            // Дані перенесли на інший ПК: ключ там не розшифрувати.
            if (Settings.OwnCertificate) throw new PanelException("Не вдалося прочитати власний сертифікат. Додайте файл .pfx ще раз.");
            return null;
        }
    }

    void Store(X509Certificate2Collection certificate)
    {
        File.WriteAllBytes(_certificatePath, _protector.Protect(certificate.Export(X509ContentType.Pfx)!));
        _certificate = null;
        Certificate();
    }

    static X509Certificate2Collection CreateCertificate(string[] names)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=Rust Server Manager PRO {Environment.MachineName}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (var name in MachineNames().Concat(names).Distinct()) san.AddDnsName(name);
        foreach (var ip in Addresses().Select(a => a.Ip).Concat([IPAddress.Loopback, IPAddress.IPv6Loopback])) san.AddIpAddress(ip);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false)); // лише для сервера
        // Телефони Apple не приймають сертифікатів, виданих більш як на 825 днів.
        return [request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(730))];
    }

    static X509Certificate2Collection Import(byte[] pfx, string? password)
    {
        var all = Read(pfx, password, X509KeyStorageFlags.Exportable);
        if (all[0].NotAfter < DateTime.Now) throw new PanelException("Строк дії цього сертифіката минув.");
        return all;
    }

    static X509Certificate2Collection Read(byte[] pfx, string? password, X509KeyStorageFlags flags)
    {
        X509Certificate2Collection all;
        try { all = X509CertificateLoader.LoadPkcs12Collection(pfx, password, flags); }
        catch (CryptographicException) { throw new PanelException("Не вдалося відкрити файл .pfx. Перевірте файл і пароль."); }
        var own = all.FirstOrDefault(c => c.HasPrivateKey) ?? throw new PanelException("У файлі .pfx немає закритого ключа.");
        return [own, .. all.Where(c => c != own)];
    }

    // ---- Адреси ----

    static string[] MachineNames()
    {
        var name = Environment.MachineName.ToLowerInvariant();
        return DnsName().IsMatch(name) ? ["localhost", name, name + ".local"] : ["localhost"];
    }

    /// <summary>Адреси IPv4 цього ПК, спершу мережі з виходом в інтернет.</summary>
    static List<(IPAddress Ip, string Network)> Addresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .Select(n => (n.Name, Ip: n.GetIPProperties()))
        .OrderByDescending(n => n.Ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
        .SelectMany(n => n.Ip.UnicastAddresses.Select(a => (a.Address, n.Name)))
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.Address.GetAddressBytes() is not [169, 254, ..])
        .ToList();

    /// <summary>
    /// Захист від підміни DNS: чужий сайт може спрямувати своє імʼя на цей ПК, але браузер тоді надішле це чуже імʼя.
    /// Адреса з цифр підмінити не дозволяє, тому її можна приймати будь-яку.
    /// </summary>
    public bool HostAllowed(HttpContext c)
    {
        var host = c.Request.Host.Host;
        if (c.Connection.LocalPort == _localPort) return host != "" && HostString.MatchesAny(host, [.. _localHosts]);
        return IPAddress.TryParse(host.Trim('[', ']'), out _) || MachineNames().Concat(Settings.Names).Contains(host, StringComparer.OrdinalIgnoreCase)
            || (Settings.OwnCertificate && _certificate?[0].MatchesHostname(host) == true);
    }

    /// <summary>Запит із цього ПК напряму. Порт для інших пристроїв завжди вважаємо чужим, навіть з localhost: там може бути тунель.</summary>
    public Origin From(HttpContext c)
    {
        var ip = c.Connection.RemoteIpAddress;
        var forwarded = c.Request.Headers.ContainsKey("X-Forwarded-For") || c.Request.Headers.ContainsKey("Forwarded");
        return new(c.Connection.LocalPort == _localPort && ip is not null && IPAddress.IsLoopback(ip) && !forwarded, ip);
    }

    public object View()
    {
        X509Certificate2? c = null;
        try { c = Certificate()?[0]; } catch (PanelException) { /* про це скаже Error */ }
        return new
        {
            Settings.Enabled, Settings.Port, Settings.Names, Settings.OwnCertificate, Error,
            listening = Settings.Enabled && _listening == Settings.Port && Busy(Settings.Port),
            addresses = Addresses().Select(a => new { ip = a.Ip.ToString(), network = a.Network }),
            machine = MachineNames() is [_, var name, ..] ? name : null,
            certificate = c is null ? null : new { fingerprint = c.GetCertHashString(HashAlgorithmName.SHA256), until = c.NotAfter }
        };
    }
}

/// <summary>Доступ з інших пристроїв, користувачі й ролі.</summary>
public static class RemoteAccessFeature
{
    const string Stamp = "stamp", UserKey = "RustServerManager.User";

    public static IServiceCollection AddRemoteAccess(this IServiceCollection services, int localPort)
    {
        services.AddSingleton<UserStore>();
        services.AddSingleton(p => ActivatorUtilities.CreateInstance<RemoteAccess>(p, localPort));
        services.AddOptions<KestrelServerOptions>().Configure<RemoteAccess>((k, remote) => { k.AddServerHeader = false; remote.Configure(k); });
        // Імена хостів перевіряє RemoteAccess.HostAllowed: у двох портів вони різні.
        services.Configure<HostFilteringOptions>(o => o.AllowedHosts = ["*"]);

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "rsmpro";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            o.CookieManager = new CookieNames();
            o.ExpireTimeSpan = TimeSpan.FromDays(14);
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c =>
            {
                c.Response.StatusCode = 403;
                return c.Response.WriteAsJsonAsync(new { error = "Це може зробити лише адміністратор." });
            };
            o.Events.OnValidatePrincipal = c =>
            {
                var user = c.HttpContext.RequestServices.GetRequiredService<UserStore>().Session(c.Principal?.Identity?.Name, c.Principal?.FindFirstValue(Stamp));
                if (user is null) c.RejectPrincipal();
                else { c.ReplacePrincipal(Principal(user)); c.HttpContext.Items[UserKey] = user; }
                return Task.CompletedTask;
            };
        });
        // Правило діє і для запитів, які хтось додасть поза групою /api: забуте лишається лише адміністратору.
        var policy = new AuthorizationPolicyBuilder(CookieAuthenticationDefaults.AuthenticationScheme).RequireAuthenticatedUser().RequireAssertion(c =>
            c.User.IsInRole(Roles.Admin) || (c.User.IsInRole(Roles.Moderator)
                && c.Resource is HttpContext http && http.GetEndpoint()?.Metadata.GetMetadata<ModeratorAllowed>() is not null)).Build();
        services.AddAuthorizationBuilder().SetDefaultPolicy(policy).SetFallbackPolicy(policy);
        return services;
    }

    /// <summary>Своє імʼя cookie для HTTPS: інакше вхід через https://localhost заважав би входу через http://localhost.</summary>
    sealed class CookieNames : ICookieManager
    {
        readonly ChunkingCookieManager _inner = new();
        static string Name(HttpContext c, string key) => c.Request.IsHttps ? "__Host-" + key : key;
        public string? GetRequestCookie(HttpContext c, string key) => _inner.GetRequestCookie(c, Name(c, key));
        public void AppendResponseCookie(HttpContext c, string key, string? value, CookieOptions o) => _inner.AppendResponseCookie(c, Name(c, key), value, o);
        public void DeleteCookie(HttpContext c, string key, CookieOptions o) => _inner.DeleteCookie(c, Name(c, key), o);
    }

    static ClaimsPrincipal Principal(User u) => new(new ClaimsIdentity(
        [new(ClaimTypes.Name, u.Name), new(ClaimTypes.Role, u.Role), new(Stamp, u.Stamp)], CookieAuthenticationDefaults.AuthenticationScheme));

    static Task SignIn(HttpContext c, User u) => c.SignInAsync(Principal(u), new AuthenticationProperties { IsPersistent = true });

    static User Me(HttpContext c) => (User)c.Items[UserKey]!;

    /// <summary>Найперша перевірка: чужі імена хоста не доходять ні до файлів, ні до входу.</summary>
    public static void UseHostCheck(this WebApplication app)
    {
        var remote = app.Services.GetRequiredService<RemoteAccess>();
        app.Use((c, next) =>
        {
            if (remote.HostAllowed(c)) return next();
            c.Response.StatusCode = 400;
            return Task.CompletedTask;
        });
    }

    /// <summary>Обриває консоль та інші довгі запити, щойно вхід перестав діяти.</summary>
    public static void UseRevocation(this WebApplication app)
    {
        var users = app.Services.GetRequiredService<UserStore>();
        app.Use(async (c, next) =>
        {
            if (!HttpMethods.IsGet(c.Request.Method) || c.Items[UserKey] is not User user) { await next(); return; }
            using var _ = users.Revoked(user).Register(c.Abort);
            await next();
        });
    }

    public static void MapSignIn(this WebApplication app)
    {
        var (users, remote) = (app.Services.GetRequiredService<UserStore>(), app.Services.GetRequiredService<RemoteAccess>());
        var open = app.MapGroup("/api").AllowAnonymous().WithMetadata(new RequestSizeLimitAttribute(16 * 1024));

        // Поле configured читає Desktop.AlreadyRunningAsync, і старих версій теж.
        open.MapGet("/session", (HttpContext c) =>
        {
            var local = remote.From(c).Local;
            var user = c.Items[UserKey] as User;
            return new { configured = users.Configured, signedIn = user is not null, name = user?.Name, role = user?.Role, local, askName = !local || users.All.Count > 1 };
        });
        open.MapPost("/setup", (HttpContext c, SignInBody b) =>
        {
            if (!remote.From(c).Local) throw new PanelException("Перший пароль можна створити лише на ПК, де працює панель.");
            return SignIn(c, users.Setup(b.Password));
        });
        open.MapPost("/login", async (HttpContext c, SignInBody b) => await SignIn(c, await users.VerifyAsync(b.Name, b.Password, remote.From(c))));
        open.MapPost("/logout", (HttpContext c) => c.SignOutAsync());
    }

    public static RouteGroupBuilder MapRemoteAccess(this RouteGroupBuilder api)
    {
        api.MapGet("/access", (HttpContext c, UserStore users, RemoteAccess remote) => new
        {
            local = remote.From(c).Local, minPassword = UserStore.MinRemotePassword,
            users = users.All.Select(u => new { u.Name, u.Role }), logins = users.Logins, remote = remote.View()
        });

        // ---- Користувачі ----
        api.MapPost("/access/users", (NewUserBody b, UserStore users) => { users.Create(b.Name, b.Role, b.Password); });
        api.MapPut("/access/users/{name}/password", async (HttpContext c, string name, SignInBody b, UserStore users) => await Keep(c, users.SetPassword(name, b.Password)));
        api.MapPut("/access/users/{name}/role", async (HttpContext c, string name, RoleBody b, UserStore users) => await Keep(c, users.SetRole(name, b.Role)));
        api.MapPost("/access/users/{name}/signout", async (HttpContext c, string name, UserStore users) => await Keep(c, users.SignOutEverywhere(name)));
        api.MapDelete("/access/users/{name}", (string name, UserStore users) => users.Delete(name));

        // ---- Власний пароль ----
        api.MapPost("/account/password", async (HttpContext c, OwnPasswordBody b, UserStore users, RemoteAccess remote) =>
        {
            await users.VerifyAsync(Me(c).Name, b.Current, remote.From(c));
            await Keep(c, users.SetPassword(Me(c).Name, b.Password));
        }).AllowModerator();

        // ---- Інші пристрої: лише за самим ПК, щоб украдений вхід не міг відкрити доступ ширше ----
        api.MapPut("/access/remote", (HttpContext c, RemoteBody b, RemoteAccess remote) =>
        {
            RequireLocal(c, remote);
            return remote.SaveAsync(new() { Enabled = b.Enabled, Port = b.Port, Names = b.Names ?? [] });
        });
        api.MapPost("/access/certificate", (HttpContext c, CertificateBody b, RemoteAccess remote) =>
        {
            RequireLocal(c, remote);
            return remote.SetCertificateAsync(b.Pfx, b.Password);
        });
        return api;
    }

    static void RequireLocal(HttpContext c, RemoteAccess remote)
    {
        if (!remote.From(c).Local) throw new PanelException("Це можна змінити лише на ПК, де працює панель.");
    }

    /// <summary>Хто змінив власний пароль чи роль, лишається у панелі на цьому пристрої.</summary>
    static Task Keep(HttpContext c, User changed) => changed.Name == Me(c).Name ? SignIn(c, changed) : Task.CompletedTask;

    record SignInBody(string? Name, string? Password);
    record NewUserBody(string? Name, string? Role, string? Password);
    record RoleBody(string? Role);
    record OwnPasswordBody(string? Current, string? Password);
    record RemoteBody(bool Enabled, int Port, string[]? Names);
    record CertificateBody(byte[]? Pfx, string? Password);
}
