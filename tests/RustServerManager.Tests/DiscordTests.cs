using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using RustServerManager.Panel;
using Microsoft.Extensions.Configuration;

public sealed class DiscordTests : IDisposable
{
    const string Token = "abcdefghijklmnopqrstuvwxyz_SECRET-0123456789";
    const string Url = "https://discord.com/api/webhooks/123456789012345678/" + Token;

    readonly string _root = Directory.CreateTempSubdirectory("ave").FullName;
    readonly ConfigStore _store;
    readonly ServerManager _servers;
    readonly HttpListener _discord = new();
    readonly string _api;
    readonly ConcurrentQueue<(string Path, JsonElement Body)> _seen = new();
    readonly ConcurrentQueue<(int Status, string Body)> _replies = new();
    DiscordNotifier _notifier;

    public DiscordTests()
    {
        _store = new ConfigStore(_root);
        _store.Save(new ServerConfig { Id = "a", RconPassword = "x", Settings = new() { Name = "Мій *сервер* {1}", Cores = [0] } });
        _servers = new ServerManager(_store, new FakeSteam(_store), new FakeOxide(_store));
        using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); _api = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}"; }
        _discord.Prefixes.Add(_api + "/");
        _discord.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                HttpListenerContext c;
                try { c = await _discord.GetContextAsync(); } catch (Exception) { return; }
                using var doc = await JsonDocument.ParseAsync(c.Request.InputStream);
                _seen.Enqueue((c.Request.RawUrl!, doc.RootElement.Clone()));
                var (status, body) = _replies.TryDequeue(out var r) ? r : (200, "{}");
                c.Response.StatusCode = status;
                c.Response.Close(Encoding.UTF8.GetBytes(body), false);
            }
        });
        _notifier = Open(_api);
    }

    DiscordNotifier Open(string api) => new(_store, _servers, new ConfigurationBuilder().AddInMemoryCollection([new("DiscordApi", api)]).Build())
    {
        Retries = [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)]
    };

    public void Dispose() { _notifier.Dispose(); _servers.Dispose(); _discord.Close(); Directory.Delete(_root, true); }

    ServerInstance A => _servers.Get("a");
    void Save(params string[] events) => _notifier.Save("a", new(Url, events, new() { ["stopped"] = "{0}: сервер зупинено.", ["crashed"] = "{0}: код {1}" }));
    string Text(int i) => _seen.ElementAt(i).Body.GetProperty("content").GetString()!;
    bool Logged(string text) => A.Log.Snapshot().Any(l => l.Text.Contains(text));

    static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++) await Task.Delay(30);
        Assert.True(done(), "Не дочекалися");
    }

    [Theory]
    [InlineData("http://discord.com/api/webhooks/123456789012345678/" + Token)]
    [InlineData("https://discord.com.evil.example/api/webhooks/123456789012345678/" + Token)]
    [InlineData("https://evil.example/https://discord.com/api/webhooks/123456789012345678/" + Token)]
    [InlineData("https://discord.com@evil.example/api/webhooks/123456789012345678/" + Token)]
    [InlineData("https://discord.com/api/webhooks/123456789012345678/" + Token + "/../x")]
    [InlineData("")]
    public void Other_addresses_are_rejected(string url)
    {
        var e = Assert.Throws<PanelException>(() => _notifier.Save("a", new(url, ["started"], null)));
        Assert.DoesNotContain(Token, e.Message);
    }

    [Fact]
    public void Webhook_is_masked_and_kept_when_field_is_empty()
    {
        Assert.Null(_notifier.View("a").Webhook);
        _notifier.Save("a", new(Url.Replace("discord.com", "discordapp.com"), ["started"], null));
        var view = _notifier.Save("a", new("", ["stopped"], null));
        Assert.Equal("https://discord.com/api/webhooks/…5678/…", view.Webhook);
        Assert.Equal(["stopped"], view.Events);
        Assert.Contains(Token, File.ReadAllText(Path.Combine(_root, "discord.json")));
        Assert.Throws<PanelException>(() => _notifier.Save("a", new("", ["невідома"], null)));
        _notifier.Delete("a");
        Assert.DoesNotContain(Token, File.ReadAllText(Path.Combine(_root, "discord.json")));
    }

    [Fact]
    public async Task Sends_chosen_events_without_mentions()
    {
        Save("stopped", "crashed");
        A.Raise("updated", "не вибрано");
        A.Raise("stopped", "Сервер зупинено.");
        A.Raise("crashed", "Сервер несподівано завершився, код 0xC0000005.");
        await Until(() => _seen.Count == 2);
        Assert.Equal([@"Мій \*сервер\* {1}: сервер зупинено.", @"Мій \*сервер\* {1}: код 0xC0000005"], [Text(0), Text(1)]);
        Assert.StartsWith($"/api/webhooks/123456789012345678/{Token}", _seen.First().Path);
        Assert.Equal("[]", _seen.First().Body.GetProperty("allowed_mentions").GetProperty("parse").GetRawText());
    }

    [Fact]
    public async Task Waits_as_long_as_discord_asks()
    {
        Save("stopped");
        _replies.Enqueue((429, """{"message":"You are being rate limited.","retry_after":0.7,"global":false}"""));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        A.Raise("stopped", "");
        await Until(() => _seen.Count == 2);
        Assert.True(clock.ElapsedMilliseconds >= 650);
        Assert.Equal(Text(0), Text(1));
        Assert.False(Logged("Discord"));
    }

    [Fact]
    public async Task Failures_do_not_block_or_leak()
    {
        Save("stopped");
        _replies.Enqueue((404, "{}"));
        A.Raise("stopped", "");
        await Until(() => Logged("Discord не прийняв сповіщення"));
        Assert.Single(_seen); // видалений вебхук не повторюємо

        _discord.Stop();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 200; i++) A.Raise("stopped", "");
        Assert.True(clock.ElapsedMilliseconds < 1000);
        await Until(() => Logged("Discord недоступний"));
        var e = await Assert.ThrowsAsync<PanelException>(() => _notifier.TestAsync("a", new(null, "{0}: тест"), default));
        Assert.DoesNotContain(Token, e.Message + string.Concat(A.Log.Snapshot().Select(l => l.Text)));
    }

    [Fact]
    public async Task Reopened_panel_does_not_announce_the_same_start_again()
    {
        Save("started");
        A.Update(c => c with { PidStarted = 111 });
        A.Raise("started", "Сервер готовий.");
        await Until(() => _seen.Count == 1);
        _notifier.Dispose();
        _notifier = Open(_api);
        A.Raise("started", "Сервер готовий.");
        A.Update(c => c with { PidStarted = 222 }); // справжній новий запуск
        A.Raise("started", "Сервер готовий.");
        await Until(() => _seen.Count == 2);
        await Task.Delay(200);
        Assert.Equal(2, _seen.Count);
    }

    [Fact]
    public async Task Test_message_uses_entered_address_and_reports_refusal()
    {
        await _notifier.TestAsync("a", new(Url, "{0}: тест"), default);
        Assert.EndsWith(": тест", Text(0));
        Assert.Null(_notifier.View("a").Webhook); // не збережено
        _replies.Enqueue((401, "{}"));
        await Assert.ThrowsAsync<PanelException>(() => _notifier.TestAsync("a", new(Url, "x"), default));
        await Assert.ThrowsAsync<PanelException>(() => _notifier.TestAsync("a", new(null, "x"), default));
    }

    [Fact]
    public void Webhook_of_deleted_server_is_forgotten()
    {
        Save("stopped");
        File.WriteAllText(Path.Combine(_root, "discord.json"), File.ReadAllText(Path.Combine(_root, "discord.json")).Replace("\"a\"", "\"gone\""));
        _notifier.Dispose();
        _notifier = Open(_api);
        Assert.DoesNotContain(Token, File.ReadAllText(Path.Combine(_root, "discord.json")));
    }
}
