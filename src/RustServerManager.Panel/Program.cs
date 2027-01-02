using System.Text.Json;
using System.Text.Json.Serialization;
using RustServerManager.Panel;
using Microsoft.AspNetCore.DataProtection;

if (args is [Updater.ApplyFlag, ..]) { Updater.Apply(args); return; }

// Зібрана програма шукає свої файли поруч із собою, звідки б її не запустили.
var published = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = published ? AppContext.BaseDirectory : null });
var port = builder.Configuration.GetValue("Port", 5080);
var url = $"http://localhost:{port}";
var openBrowser = builder.Configuration.GetValue("OpenBrowser", false);
if (await Desktop.AlreadyRunningAsync(port))
{
    if (openBrowser) Desktop.Open(url);
    return;
}
builder.WebHost.ConfigureKestrel(k => k.ListenLocalhost(port));

var store = new ConfigStore(builder.Configuration["DataDir"] ?? Path.Combine(builder.Environment.ContentRootPath, "data"));
builder.Services.AddSingleton(store);
builder.Logging.AddProvider(new FileLog(Path.Combine(store.Root, "panel.log")));
builder.Services.AddSingleton(_ =>
{
    var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("RustPanel/1.0");
    return http;
});
builder.Services.AddSingleton<SteamCmd>();
builder.Services.AddSingleton<OxideService>();
builder.Services.AddSingleton<PluginService>();
builder.Services.AddSingleton<GitHubReleases>();
builder.Services.AddSingleton<HarmonyUpdates>();
builder.Services.AddSingleton<Updater>();
builder.Services.AddSingleton<ServerManager>();
builder.Services.AddSingleton<Scheduler>();
builder.Services.AddHostedService(p => p.GetRequiredService<Scheduler>());
builder.Services.AddBackups().AddAutostart().AddDiscord().AddWipes().AddMapPreview().AddMapBuilder().AddPlayers().AddAutoUpdate().AddCustomMaps().AddOxidePermissions().AddRemoteAccess(port);
builder.Services.AddDataProtection().SetApplicationName("Rust Server Manager PRO")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(store.Root, "keys"))).ProtectKeysWithDpapi();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

var app = builder.Build();
var servers = app.Services.GetRequiredService<ServerManager>(); // одразу підхоплює сервери, що вже працюють

app.UseHostCheck();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'";
    ctx.Response.Headers.XContentTypeOptions = "nosniff";
    // Чужий сайт не може додати власний заголовок без дозволу CORS.
    if (!HttpMethods.IsGet(ctx.Request.Method) && !ctx.Request.Headers.ContainsKey("X-Panel"))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    try { await next(); }
    catch (Exception e) when (!ctx.Response.HasStarted && e is PanelException or HttpRequestException or BadHttpRequestException)
    {
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsJsonAsync(new
        {
            error = e switch
            {
                HttpRequestException => "Не вдалося звʼязатися з umod.org або GitHub. Перевірте інтернет і спробуйте ще раз.",
                BadHttpRequestException => "Перевірте, чи всі поля заповнено правильно.",
                _ => e.Message
            }
        });
    }
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });
app.UseAuthentication();
app.UseAuthorization();
app.UseRevocation();

app.MapSignIn();
var api = app.MapGroup("/api").RequireAuthorization();

// ---- Сервери ----
api.MapGet("/overview", (HttpContext c) => new
{
    machine = new { cpuCount = Machine.CpuCount, cpuPercent = Machine.CpuPercent(), totalRamMb = Machine.TotalRamMb, usedRamMb = Machine.UsedRamMb, cpuHistory = servers.CpuHistory.Points },
    historySeconds = History.Seconds, historyCapacity = History.Capacity,
    servers = c.User.IsInRole(Roles.Admin) ? servers.All.Select(View) : servers.All.Select(ModeratorView)
}).AllowModerator();
api.MapGet("/defaults", () => servers.Defaults());
api.MapPost("/warnings", (ServerSettings s, string? id) => servers.Warnings(id, s));
api.MapPost("/servers", (ServerSettings s) => { var server = servers.Create(s); server.Install(); return View(server); });
api.MapPut("/servers/{id}", (string id, ServerSettings s) => { servers.Update(id, s); return View(servers.Get(id)); });
api.MapPost("/servers/{id}/delete", (string id, DeleteBody b) => servers.Delete(id, b.Name));
api.MapPost("/servers/{id}/install", (string id) => servers.Get(id).Install());
api.MapPost("/servers/{id}/cancel", (string id) => servers.Get(id).CancelOperation());
api.MapPost("/servers/{id}/start", (string id) => servers.Get(id).Start()).AllowModerator();
api.MapPost("/servers/{id}/stop", (string id) => servers.Get(id).StopAsync()).AllowModerator();
api.MapPost("/servers/{id}/restart", (string id) => servers.Get(id).RestartAsync()).AllowModerator();

// ---- Консоль ----
api.MapPost("/servers/{id}/command", (string id, CommandBody b) => servers.Get(id).CommandAsync(b.Command));
api.MapGet("/servers/{id}/console", async (string id, HttpContext c) =>
{
    var log = servers.Get(id).Log;
    long.TryParse(c.Request.Headers["Last-Event-ID"], out var after);
    var (history, live) = log.Subscribe(after);
    using var closing = CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted, app.Lifetime.ApplicationStopping);
    c.Response.ContentType = "text/event-stream";
    c.Response.Headers.CacheControl = "no-store";
    try
    {
        foreach (var line in history) await Write(line);
        await c.Response.Body.FlushAsync(closing.Token);
        while (await live.Reader.WaitToReadAsync(closing.Token))
        {
            while (live.Reader.TryRead(out var line)) await Write(line);
            await c.Response.Body.FlushAsync(closing.Token);
        }
    }
    catch (OperationCanceledException) { }
    finally { log.Unsubscribe(live); }

    Task Write(ConsoleLine l) => c.Response.WriteAsync(
        $"id: {l.Seq}\ndata: {JsonSerializer.Serialize(l, JsonSerializerOptions.Web)}\n\n", closing.Token);
}).AllowModerator();

// ---- server.cfg ----
api.MapGet("/servers/{id}/cfg", (string id) =>
{
    var path = servers.Get(id).CfgPath;
    // serverauto.cfg веде сама гра. Його значення діють, якщо параметра немає в server.cfg.
    var auto = Path.Combine(Path.GetDirectoryName(path)!, "serverauto.cfg");
    return new { text = Read(path), auto = Read(auto) };
    static string Read(string file) => File.Exists(file) ? File.ReadAllText(file) : "";
});
api.MapPut("/servers/{id}/cfg", (string id, TextBody b) =>
{
    var path = servers.Get(id).CfgPath;
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, b.Text);
});

// ---- uMod і плагіни ----
api.MapPost("/servers/{id}/oxide", (string id) => servers.Get(id).InstallOxide());
api.MapPost("/servers/{id}/oxide/remove", (string id) => servers.Get(id).RemoveOxide());
api.MapGet("/oxide/latest", async (OxideService o, CancellationToken ct) => new { version = (await o.LatestAsync(ct)).Version });
api.MapGet("/plugins/search", (PluginService p, string? q, int? page, CancellationToken ct) => p.SearchAsync(q ?? "", Math.Max(1, page ?? 1), ct));
api.MapGet("/servers/{id}/plugins", (string id, PluginService p) => p.List(servers.Get(id).Dir));
api.MapPost("/servers/{id}/plugins/umod/{slug}", async (string id, string slug, PluginService p, CancellationToken ct) =>
    new { name = await p.InstallFromUmodAsync(WithOxide(id).Dir, slug, ct) });
api.MapPost("/servers/{id}/plugins/upload/{file}", async (string id, string file, PluginService p, HttpRequest r) =>
{
    using var body = new MemoryStream();
    await r.Body.CopyToAsync(body);
    p.Save(WithOxide(id).Dir, file, body.ToArray());
});
api.MapPost("/servers/{id}/plugins/{name}/enable", (string id, string name, PluginService p) => p.SetEnabled(servers.Get(id).Dir, name, true));
api.MapPost("/servers/{id}/plugins/{name}/disable", (string id, string name, PluginService p) => p.SetEnabled(servers.Get(id).Dir, name, false));
api.MapDelete("/servers/{id}/plugins/{name}", (string id, string name, PluginService p) => p.Delete(servers.Get(id).Dir, name));
api.MapGet("/servers/{id}/plugins/{name}/config", (string id, string name, PluginService p) => new TextBody(p.ReadConfig(servers.Get(id).Dir, name)));
api.MapPut("/servers/{id}/plugins/{name}/config", async (string id, string name, TextBody b, PluginService p) =>
{
    var server = servers.Get(id);
    p.WriteConfig(server.Dir, name, b.Text);
    if (server.State == ServerState.Running) await server.CommandAsync($"oxide.reload {name}");
});

// ---- Harmony ----
api.MapGet("/servers/{id}/harmony", (string id) => HarmonyMods.List(servers.Get(id).Dir));
api.MapPost("/servers/{id}/harmony/upload/{file}", async (string id, string file, HttpRequest r) =>
{
    using var body = new MemoryStream();
    await r.Body.CopyToAsync(body);
    return new { live = await HarmonyMods.SaveAsync(servers.Get(id), file, body.ToArray()) };
});
api.MapPost("/servers/{id}/harmony/{name}/enable", async (string id, string name) => new { live = await HarmonyMods.SetEnabledAsync(servers.Get(id), name, true) });
api.MapPost("/servers/{id}/harmony/{name}/disable", async (string id, string name) => new { live = await HarmonyMods.SetEnabledAsync(servers.Get(id), name, false) });
api.MapPost("/servers/{id}/harmony/{name}/reload", (string id, string name) => HarmonyMods.ReloadAsync(servers.Get(id), name));
api.MapGet("/servers/{id}/harmony/{name}/config", (string id, string name, string? file) => HarmonyConfigs.Read(servers.Get(id).Dir, name, file));
api.MapPut("/servers/{id}/harmony/{name}/config", async (string id, string name, FileBody b) => new { live = await HarmonyConfigs.SaveAsync(servers.Get(id), name, b.File, b.Text) });
api.MapDelete("/servers/{id}/harmony/{name}", (string id, string name) => HarmonyMods.DeleteAsync(servers.Get(id), name));
api.MapGet("/servers/{id}/harmony/updates", (string id, bool? fresh, HarmonyUpdates u, CancellationToken ct) => u.CheckAsync(servers.Get(id), fresh == true, ct));
api.MapPost("/servers/{id}/harmony/github", (string id, RepoBody b, HarmonyUpdates u, CancellationToken ct) => u.InstallAsync(servers.Get(id), b.Repo, b.File, ct, fresh: b.File is null));
api.MapPost("/servers/{id}/harmony/{name}/source", (string id, string name, RepoBody b, HarmonyUpdates u, CancellationToken ct) => u.SetSourceAsync(servers.Get(id), name, b.Repo, ct));
api.MapPost("/servers/{id}/harmony/{name}/update", (string id, string name, HarmonyUpdates u, CancellationToken ct) => u.UpdateAsync(servers.Get(id), name, ct));

// ---- Окремі можливості ----
api.MapSchedules().MapBackups().MapAutostart().MapDiscord().MapWipes().MapMapPreview().MapMapBuilder().MapPlayers().MapAutoUpdate().MapCustomMaps().MapOxidePermissions().MapRemoteAccess();

// ---- Панель ----
api.MapGet("/update", (bool? fresh, Updater u, CancellationToken ct) => u.CheckAsync(fresh == true, ct));
api.MapPost("/update", (Updater u) => u.StartAsync(CancellationToken.None));
api.MapPost("/shutdown", () => { _ = Task.Delay(300).ContinueWith(_ => app.Lifetime.StopApplication(), TaskScheduler.Default); });

Tray? tray = null;
app.Lifetime.ApplicationStarted.Register(() =>
{
    _ = app.Services.GetRequiredService<RemoteAccess>().StartAsync();
    if (builder.Configuration.GetValue("Tray", true)) tray = new Tray(app.Environment.WebRootPath, () => Desktop.Open(url), app.Lifetime.StopApplication);
    app.Services.GetRequiredService<Updater>().CleanUp();
    if (openBrowser) Desktop.Open(url);
});
app.Lifetime.ApplicationStopping.Register(() => tray?.Dispose());
try { await app.RunAsync(); }
catch (IOException e) // порт зайняла інша програма
{
    app.Logger.LogError(e, "Start failed");
    Desktop.ShowError($"Порт {port} уже зайнятий іншою програмою. Змініть Port у файлі appsettings.json.\n\n{e.Message}");
}

ServerInstance WithOxide(string id)
{
    var s = servers.Get(id);
    return s.Config.OxideVersion is not null ? s : throw new PanelException("Спершу встановіть uMod на вкладці «Моди».");
}

object View(ServerInstance s) => new
{
    id = s.Config.Id, color = s.Config.Color, settings = s.Config.Settings, state = s.State, activity = s.Activity,
    oxideVersion = s.Config.OxideVersion, players = s.Players, fps = s.Fps, cpuPercent = s.CpuPercent, memoryMb = s.MemoryMb,
    autoStart = s.Config.AutoStart, restartPending = s.RestartPending, needsRestart = s.NeedsRestart, cpuHistory = s.CpuHistory.Points, dir = s.Dir
};

/// <summary>Без шляхів на диску, портів RCON і решти налаштувань: модератору вони не потрібні.</summary>
object ModeratorView(ServerInstance s) => new
{
    id = s.Config.Id, color = s.Config.Color, state = s.State, activity = s.Activity,
    settings = new { s.Config.Settings.Name, s.Config.Settings.GamePort, s.Config.Settings.MaxPlayers, s.Config.Settings.Cores, s.Config.Settings.MemoryMb },
    oxideVersion = s.Config.OxideVersion, players = s.Players, fps = s.Fps, cpuPercent = s.CpuPercent, memoryMb = s.MemoryMb,
    restartPending = s.RestartPending, needsRestart = s.NeedsRestart, cpuHistory = s.CpuHistory.Points
};

record CommandBody(string Command);
record DeleteBody(string Name);
record TextBody(string Text);
record FileBody(string File, string Text);
record RepoBody(string Repo, string? File);
