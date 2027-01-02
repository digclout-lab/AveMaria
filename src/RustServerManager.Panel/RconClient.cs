using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace RustServerManager.Panel;

/// <summary>Клієнт WebRCON. Відповіді зіставляються з командами за Identifier.</summary>
public sealed class RconClient : IDisposable
{
    record Packet(int Identifier, string? Message, string? Name = null);

    readonly ClientWebSocket _ws = new();
    readonly ConcurrentDictionary<int, TaskCompletionSource<string>> _pending = new();
    readonly SemaphoreSlim _sendLock = new(1, 1);
    int _nextId = 1000;

    public bool Connected => _ws.State == WebSocketState.Open;

    public async Task ConnectAsync(int port, string password, CancellationToken ct)
    {
        _ws.Options.Proxy = null;
        await _ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/{password}"), ct);
        _ = ReceiveLoop();
    }

    /// <summary>Повертає відповідь або null, якщо сервер не відповів за відведений час.</summary>
    public async Task<string?> SendAsync(string command, TimeSpan timeout)
    {
        var id = Interlocked.Increment(ref _nextId);
        var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = reply;
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new Packet(id, command, "Rust Server Manager PRO"));
            await _sendLock.WaitAsync();
            try { await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None); }
            finally { _sendLock.Release(); }
            return await reply.Task.WaitAsync(timeout);
        }
        catch (Exception e) when (e is TimeoutException or WebSocketException or OperationCanceledException
            or ObjectDisposedException or InvalidOperationException) { return null; }
        finally { _pending.TryRemove(id, out _); }
    }

    async Task ReceiveLoop()
    {
        var buffer = new byte[16384];
        try
        {
            while (_ws.State == WebSocketState.Open)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await _ws.ReceiveAsync(buffer, CancellationToken.None);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    message.Write(buffer, 0, r.Count);
                } while (!r.EndOfMessage);
                try
                {
                    var p = JsonSerializer.Deserialize<Packet>(Encoding.UTF8.GetString(message.ToArray()));
                    if (p is not null && _pending.TryGetValue(p.Identifier, out var t)) t.TrySetResult(p.Message ?? "");
                }
                catch (JsonException) { /* чужий формат: цей пакет не є відповіддю на команду */ }
            }
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException) { }
        finally
        {
            foreach (var t in _pending.Values) t.TrySetCanceled();
            _ws.Dispose();
        }
    }

    public void Dispose() => _ws.Dispose();
}
