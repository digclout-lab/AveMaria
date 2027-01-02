using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace RustServerManager.Panel;

/// <summary>Сповіщення одного сервера. Texts: шаблони мовою сторінки, {0} назва сервера, {1} подробиці.</summary>
public record DiscordSettings
{
    /// <summary>Секрет: хто знає адресу, той може писати в канал. Не показувати й не писати в журнал.</summary>
    public string Webhook { get; init; } = "";
    public string[] Events { get; init; } = [];
    public Dictionary<string, string> Texts { get; init; } = [];
    /// <summary>Запуск, про який уже повідомлено (ServerConfig.PidStarted).</summary>
    public long Announced { get; init; }
}

public record DiscordBody(string? Webhook, string[]? Events, Dictionary<string, string>? Texts);
public record DiscordTest(string? Webhook, string? Text);
public record DiscordView(string? Webhook, string[] Events);

/// <summary>Надсилає події серверів у Discord. Кожен сервер має свою чергу, тож недоступний вебхук нікого не гальмує.</summary>
public sealed partial class DiscordNotifier : IHostedService, IDisposable
{
    static readonly string[] Kinds = ["started", "stopped", "crashed", "wiped", "updated", "failed"];
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(15);

    readonly ServerManager _servers;
    readonly string _path, _api;
    readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
    readonly CancellationTokenSource _closing = new();
    readonly ConcurrentDictionary<string, Lazy<Channel<string>>> _queues = new();
    readonly Lock _lock = new();
    Dictionary<string, DiscordSettings> _all;

    /// <summary>Паузи перед повторами, коли Discord недоступний (коротші в тестах).</summary>
    public TimeSpan[] Retries { get; init; } = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    public DiscordNotifier(ConfigStore store, ServerManager servers, IConfiguration config)
    {
        (_servers, _path, _api) = (servers, Path.Combine(store.Root, "discord.json"), config["DiscordApi"] ?? "https://discord.com");
        _all = File.Exists(_path) ? JsonSerializer.Deserialize<Dictionary<string, DiscordSettings>>(File.ReadAllText(_path)) ?? [] : [];
        // Вебхуки видалених серверів не зберігаємо.
        if (_all.Keys.Except(servers.All.Select(s => s.Config.Id)).Any()) Change(_ => { });
        servers.Event += OnEvent;
    }

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StopAsync(CancellationToken ct) { _closing.Cancel(); return Task.CompletedTask; }
    public void Dispose() { _servers.Event -= OnEvent; _closing.Cancel(); _http.Dispose(); }

    DiscordSettings? Find(string id) { lock (_lock) return _all.GetValueOrDefault(id); }

    void Change(Action<Dictionary<string, DiscordSettings>> change)
    {
        lock (_lock)
        {
            var known = _servers.All.Select(s => s.Config.Id).ToHashSet();
            var next = _all.Where(p => known.Contains(p.Key)).ToDictionary();
            change(next);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(next, Json));
            File.Move(_path + ".tmp", _path, true);
            _all = next;
        }
    }

    // ---- Налаштування ----

    public DiscordView View(string id)
    {
        _servers.Get(id);
        return Find(id) is { } s ? new($"https://discord.com/api/webhooks/…{Parse(s.Webhook).Id[^4..]}/…", s.Events) : new(null, []);
    }

    public DiscordView Save(string id, DiscordBody body)
    {
        var server = _servers.Get(id);
        var events = (body.Events ?? []).Distinct().ToArray();
        var texts = body.Texts ?? [];
        if (events.Except(Kinds).Any() || texts.Any(t => !Kinds.Contains(t.Key) || t.Value is null || t.Value.Length > 300))
            throw new PanelException("Перевірте, чи всі поля заповнено правильно.");
        var webhook = Webhook(id, body.Webhook);
        // Сервер уже працює: про цей запуск не повідомляємо і після перезапуску панелі.
        var announced = server.State == ServerState.Running ? server.Config.PidStarted : 0;
        Change(all => all[id] = new() { Webhook = webhook, Events = events, Texts = texts, Announced = Math.Max(announced, all.GetValueOrDefault(id)?.Announced ?? 0) });
        return View(id);
    }

    public void Delete(string id) => Change(all => all.Remove(id));

    /// <summary>Нова адреса або, якщо поле порожнє, збережена.</summary>
    string Webhook(string id, string? entered)
    {
        if (entered?.Trim() is not { Length: > 0 } url) return Find(id)?.Webhook ?? throw new PanelException("Вставте адресу вебхука.");
        Parse(url);
        return url;
    }

    static (string Id, string Token) Parse(string url) => WebhookPattern().Match(url) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value)
        : throw new PanelException("Це не адреса вебхука Discord. Вона починається з https://discord.com/api/webhooks/");

    [GeneratedRegex(@"^https://(?:discord|discordapp)\.com/api/webhooks/([0-9]{5,25})/([A-Za-z0-9_-]{20,200})\z")]
    private static partial Regex WebhookPattern();

    // ---- Події ----

    void OnEvent(ServerInstance server, string kind, string text)
    {
        var id = server.Config.Id;
        if (Find(id) is not { } s) return;
        if (kind == "started")
        {
            // Панель, яку відкрили знову, теж бачить «сервер готовий», хоч він і не перезапускався.
            if (server.Config.PidStarted == s.Announced) return;
            Change(all => { if (all.TryGetValue(id, out var now)) all[id] = now with { Announced = server.Config.PidStarted }; });
        }
        if (!s.Events.Contains(kind)) return;
        var details = kind == "crashed" ? CodePattern().Match(text) is { Success: true } code ? code.Value : "?" : text;
        Enqueue(server, Compose(s.Texts.GetValueOrDefault(kind) is { Length: > 0 } t ? t : "{0}: {1}", server.Config.Settings.Name, details));
    }

    [GeneratedRegex("0x[0-9A-F]+")]
    private static partial Regex CodePattern();
    [GeneratedRegex(@"[\\*_~`|>#\[\]()<]")]
    private static partial Regex MarkdownPattern();

    /// <summary>Підставляє значення за один прохід, щоб назва сервера «{1}» лишилася назвою.</summary>
    static string Compose(string template, string name, string details) => Regex.Replace(template, @"\{([01])\}",
        m => MarkdownPattern().Replace(m.Groups[1].Value == "0" ? name : details, @"\$0"));

    void Enqueue(ServerInstance server, string text) => _queues.GetOrAdd(server.Config.Id, key => new(() =>
    {
        // Коли Discord довго недоступний, важливіші останні події.
        var queue = Channel.CreateBounded<string>(new BoundedChannelOptions(30) { FullMode = BoundedChannelFullMode.DropOldest });
        _ = Task.Run(() => PumpAsync(server, queue.Reader));
        return queue;
    })).Value.Writer.TryWrite(text);

    async Task PumpAsync(ServerInstance server, ChannelReader<string> queue)
    {
        try
        {
            await foreach (var text in queue.ReadAllAsync(_closing.Token))
                try { await DeliverAsync(server, text); }
                catch (Exception e) when (e is not OperationCanceledException) { server.Log.Add("error", "Сповіщення в Discord не надіслано."); }
        }
        catch (OperationCanceledException) { }
    }

    async Task DeliverAsync(ServerInstance server, string text)
    {
        for (var attempt = 0; ; attempt++)
        {
            // Адресу беремо щоразу: доки чекали, людина могла змінити її або вимкнути сповіщення.
            if (Find(server.Config.Id) is not { } s) return;
            var (status, wait) = await PostAsync(s.Webhook, text, _closing.Token);
            if (status is >= 200 and < 300) return;
            if (status is >= 300 and < 500 and not 429)
            {
                server.Log.Add("error", "Discord не прийняв сповіщення. Можливо, вебхук видалено.");
                return;
            }
            if (attempt >= Retries.Length || wait > LongestWait)
            {
                server.Log.Add("error", "Discord недоступний, сповіщення не надіслано.");
                return;
            }
            await Task.Delay(wait ?? Retries[attempt], _closing.Token);
        }
    }

    public async Task TestAsync(string id, DiscordTest body, CancellationToken ct)
    {
        var name = _servers.Get(id).Config.Settings.Name;
        var text = body.Text is { Length: > 0 and <= 300 } t ? t : "{0}";
        var (status, wait) = await PostAsync(Webhook(id, body.Webhook), Compose(text, name, ""), ct);
        if (status is >= 200 and < 300) return;
        throw new PanelException(status switch
        {
            429 => $"Discord просить зачекати {Math.Ceiling((wait ?? TimeSpan.FromSeconds(60)).TotalSeconds):0} с. Спробуйте пізніше.",
            >= 300 and < 500 => "Discord не прийняв повідомлення. Перевірте адресу вебхука: можливо, його видалено.",
            _ => "Discord не відповідає. Перевірте інтернет і спробуйте ще раз."
        });
    }

    /// <summary>Код відповіді (0: немає звʼязку) і скільки просять зачекати. Помилок не кидає, щоб адреса не потрапила в журнал.</summary>
    async Task<(int Status, TimeSpan? Wait)> PostAsync(string webhook, string text, CancellationToken ct)
    {
        var (id, token) = Parse(webhook);
        if (text.Length > 2000) text = text[..1999] + "…";
        try
        {
            // flags 4: без попереднього перегляду посилань
            using var response = await _http.PostAsJsonAsync($"{_api}/api/webhooks/{id}/{token}?wait=true",
                new { content = text, flags = 4, allowed_mentions = new { parse = Array.Empty<string>() } }, ct);
            return ((int)response.StatusCode, response.StatusCode == HttpStatusCode.TooManyRequests ? await WaitAsync(response, ct) : null);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { return (0, null); }
    }

    static async Task<TimeSpan?> WaitAsync(HttpResponseMessage response, CancellationToken ct)
    {
        double? seconds = response.Headers.RetryAfter?.Delta?.TotalSeconds;
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            seconds = doc.RootElement.GetProperty("retry_after").GetDouble();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { /* лишається заголовок */ }
        return seconds is { } s ? TimeSpan.FromSeconds(Math.Clamp(s, 0, 86400)) : null;
    }
}

/// <summary>Сповіщення в Discord.</summary>
public static class DiscordFeature
{
    public static IServiceCollection AddDiscord(this IServiceCollection services) => services
        .AddSingleton<DiscordNotifier>().AddHostedService(p => p.GetRequiredService<DiscordNotifier>());

    public static RouteGroupBuilder MapDiscord(this RouteGroupBuilder api)
    {
        api.MapGet("/servers/{id}/discord", (string id, DiscordNotifier d) => d.View(id));
        api.MapPut("/servers/{id}/discord", (string id, DiscordBody b, DiscordNotifier d) => d.Save(id, b));
        api.MapDelete("/servers/{id}/discord", (string id, DiscordNotifier d) => d.Delete(id));
        api.MapPost("/servers/{id}/discord/test", (string id, DiscordTest b, DiscordNotifier d, CancellationToken ct) => d.TestAsync(id, b, ct));
        return api;
    }
}
