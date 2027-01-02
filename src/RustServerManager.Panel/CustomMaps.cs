using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <summary>Що відомо про файл карти за посиланням. Url пряме, навіть якщо людина дала сторінку Dropbox чи Google Drive. Saved: на сервері вже є світ із такою назвою.</summary>
public record MapCheck(string Url, string World, long? Size, bool Saved, List<string> Warnings);

/// <summary>Власні карти за посиланням. Файл завантажують і сервер, і кожен гравець, тому він має бути в інтернеті.</summary>
public partial class CustomMaps
{
    /// <summary>Найменша версія формату .map, яку завантажує гра (WorldSerialization.Version).</summary>
    const uint FormatVersion = 10;

    // Окремий клієнт: сторінка чекає на відповідь, а чужий сайт може мовчати.
    static readonly HttpClient Http = CreateClient();
    static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RustServerManagerPRO");
        return http;
    }

    public TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Перевірка без інтернету. Порожнє посилання: звичайна карта.</summary>
    public static void Validate(ServerSettings s)
    {
        if (s.LevelUrl == "") return;
        if (s.LevelUrl is not { Length: <= 1000 } url || url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\'' or '\\' or '<' or '>')
            || !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host == "")
            throw new PanelException("Посилання на карту має починатися з http:// або https:// і не містити пробілів чи лапок.");
        if (WorldName(url).AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || WorldName(url).Trim(' ', '.') == "")
            throw new PanelException("Посилання має закінчуватися назвою файлу, наприклад island.map. За нею гра називає збереження світу.");
        if (s.Level != "Procedural Map")
            throw new PanelException("Власна карта працює лише з типом «Процедурна». Змініть тип карти або приберіть посилання на вкладці «Карта».");
    }

    /// <summary>
    /// Назва світу так, як її рахує гра (World.Name): від останньої скісної риски до останньої крапки, разом із запитом після «?».
    /// Файл збереження зветься «назва.версія.sav», тож дві карти з однаковою назвою файлу ділять одне збереження.
    /// </summary>
    public static string WorldName(string url)
    {
        var text = WebUtility.UrlDecode(url);
        text = text[(text.LastIndexOfAny(['/', '\\', ':']) + 1)..];
        return text.LastIndexOf('.') is >= 0 and var dot ? text[..dot] : text;
    }

    /// <summary>Замінює сторінку перегляду Dropbox чи Google Drive прямим посиланням на файл.</summary>
    public static string Direct(string url)
    {
        url = url.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        if (uri.Host is "dropbox.com" or "www.dropbox.com")
        {
            var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => p.Split('=')[0] is not ("dl" or "raw"));
            return $"{uri.GetLeftPart(UriPartial.Path)}?{string.Join('&', query.Append("dl=1"))}";
        }
        // Назва в кінці потрібна грі: без неї імʼя збереження містило б заборонений знак «?».
        if (uri.Host is "drive.google.com" or "docs.google.com" && DriveId().Match(url) is { Success: true } id)
            return $"https://drive.usercontent.google.com/download?export=download&confirm=t&id={id.Groups[1].Value}&name=/drive-{id.Groups[1].Value[..10]}.map";
        return url;
    }

    /// <summary>Завантажує початок файлу й переконується, що це карта Rust. Кидає PanelException, якщо сервер не зміг би її взяти.</summary>
    public async Task<MapCheck> CheckAsync(ServerInstance server, string? link, CancellationToken ct)
    {
        var url = Direct(link ?? "");
        if (url == "") throw new PanelException("Вставте посилання на файл .map.");
        Validate(server.Config.Settings with { LevelUrl = url, Level = "Procedural Map" });

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        long? size;
        var head = new byte[512];
        int read;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode)
                throw new PanelException($"Сайт не віддав файл, код {(int)response.StatusCode}. Перевірте посилання і чи відкрито доступ усім.");
            size = response.Content.Headers.ContentLength;
            await using var body = await response.Content.ReadAsStreamAsync(limit.Token);
            read = await body.ReadAtLeastAsync(head, head.Length, false, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new PanelException("Сайт не відповів вчасно. Спробуйте ще раз або розмістіть файл деінде."); }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new PanelException("Не вдалося відкрити посилання. Перевірте адресу сайту."); }

        CheckHead(head.AsSpan(0, read));
        var world = WorldName(url);
        var warnings = new List<string>();
        if (await IsPrivateAsync(new Uri(url), limit.Token))
            warnings.Add("Ця адреса доступна лише у вашій мережі. Гравці з інтернету не завантажать карту і не зайдуть на сервер.");
        var saved = HasSave(server, world);
        if (saved && url != server.Config.Settings.LevelUrl)
            warnings.Add($"На сервері вже є збережений світ «{world}». Гра впізнає світ за назвою файлу, тому завантажить його разом зі старими будівлями. Якщо це інша карта, спершу перейменуйте файл .map.");
        return new MapCheck(url, world, size, saved, warnings);
    }

    static void CheckHead(ReadOnlySpan<byte> head)
    {
        if (Encoding.UTF8.GetString(head).TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith('<'))
            throw new PanelException("За посиланням відкривається сторінка сайту, а не файл. Потрібне пряме посилання, яке одразу завантажує .map.");
        if (head.Length < 16 || BitConverter.ToUInt32(head) is 0 or > 1000) throw new PanelException("Це не карта Rust. Потрібен файл .map, без архіву.");
        if (BitConverter.ToUInt32(head) < FormatVersion) throw new PanelException("Карту зроблено для старої версії Rust. Відкрийте її в RustEdit і збережіть ще раз.");
    }

    static bool HasSave(ServerInstance server, string world) => Path.GetDirectoryName(Path.GetDirectoryName(server.CfgPath)) is { } dir && Directory.Exists(dir)
        && Directory.EnumerateFiles(dir, "*.sav").Any(f => SaveSuffix().Replace(Path.GetFileName(f), "").Equals(world, StringComparison.OrdinalIgnoreCase));

    static async Task<bool> IsPrivateAsync(Uri uri, CancellationToken ct)
    {
        try { return (await Dns.GetHostAddressesAsync(uri.DnsSafeHost, ct)).All(IsPrivate); }
        catch (SocketException) { return false; } // файл щойно завантажився, отже адреса справна
    }

    public static bool IsPrivate(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a) || a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal || a.IsIPv6SiteLocal) return true;
        return a.GetAddressBytes() is [var x, var y, _, _] && (x is 0 or 10 || x == 172 && y is >= 16 and < 32 || x == 192 && y == 168 || x == 169 && y == 254 || x == 100 && y is >= 64 and < 128);
    }

    [GeneratedRegex(@"(?:/d/|[?&]id=)([A-Za-z0-9_-]{10,200})")] private static partial Regex DriveId();
    [GeneratedRegex(@"\.\d+\.sav\z")] private static partial Regex SaveSuffix();
}

public static class CustomMapsFeature
{
    record UrlBody(string? Url);

    public static IServiceCollection AddCustomMaps(this IServiceCollection services) => services.AddSingleton<CustomMaps>();

    public static RouteGroupBuilder MapCustomMaps(this RouteGroupBuilder api)
    {
        api.MapPost("/servers/{id}/map/custom/check", (string id, UrlBody b, ServerManager servers, CustomMaps maps, CancellationToken ct) => maps.CheckAsync(servers.Get(id), b.Url, ct));
        api.MapPut("/servers/{id}/map/custom", async (string id, UrlBody b, ServerManager servers, CustomMaps maps, CancellationToken ct) =>
        {
            var url = (await maps.CheckAsync(servers.Get(id), b.Url, ct)).Url;
            servers.Update(id, servers.Get(id).Config.Settings with { LevelUrl = url, Level = "Procedural Map" });
        });
        api.MapDelete("/servers/{id}/map/custom", (string id, ServerManager servers) =>
            servers.Update(id, servers.Get(id).Config.Settings with { LevelUrl = "" }));
        return api;
    }
}
