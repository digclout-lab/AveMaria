using System.Threading.Channels;

namespace RustServerManager.Panel;

/// <summary>Останні рядки консолі та підписки на нові.</summary>
public class ConsoleLog
{
    const int Capacity = 2000;
    readonly Lock _lock = new();
    readonly Queue<ConsoleLine> _lines = new();
    readonly List<Channel<ConsoleLine>> _subscribers = [];
    // Номери зростають і після перезапуску панелі, тож браузер не пропустить нові рядки.
    long _seq = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000;

    public void Add(string kind, string text)
    {
        lock (_lock)
        {
            foreach (var part in text.Split('\n'))
            {
                var line = new ConsoleLine(++_seq, DateTime.Now, kind, part.TrimEnd('\r'));
                _lines.Enqueue(line);
                if (_lines.Count > Capacity) _lines.Dequeue();
                foreach (var s in _subscribers) s.Writer.TryWrite(line);
            }
        }
    }

    public List<ConsoleLine> Snapshot() { lock (_lock) return [.. _lines]; }

    public (List<ConsoleLine> History, Channel<ConsoleLine> Live) Subscribe(long after)
    {
        var channel = Channel.CreateBounded<ConsoleLine>(
            new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest });
        lock (_lock)
        {
            _subscribers.Add(channel);
            return (_lines.Where(l => l.Seq > after).ToList(), channel);
        }
    }

    public void Unsubscribe(Channel<ConsoleLine> channel) { lock (_lock) _subscribers.Remove(channel); }
}
