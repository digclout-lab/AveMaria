using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

/// <summary>
/// Готує журнал Rust до показу. Rust пише повідомлення двічі: звичайним текстом і ще раз
/// з кодами кольору. Повтор прибирається, пароль RCON приховується.
/// </summary>
public partial class LogFilter(string secret)
{
    const int Remembered = 500;
    readonly Queue<string> _recent = new();
    bool _colored;

    /// <summary>Повертає рядок для показу або null, якщо це повтор.</summary>
    public string? Next(string raw)
    {
        raw = raw.TrimEnd('\r');
        // Кольорове повідомлення може займати кілька рядків, код скидання стоїть лише в останньому.
        var colored = _colored || raw.StartsWith('\e');
        if (colored) _colored = !raw.Contains("\e[0m");
        var text = Ansi().Replace(raw, "");
        if (secret.Length > 0) text = text.Replace(secret, "•••");
        if (colored && _recent.Contains(text)) return null;
        _recent.Enqueue(text);
        if (_recent.Count > Remembered) _recent.Dequeue();
        return text;
    }

    [GeneratedRegex(@"\e\[[0-9;]*m")] private static partial Regex Ansi();
}
