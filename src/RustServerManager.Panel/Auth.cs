using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustServerManager.Panel;

public static class Roles
{
    public const string Admin = "admin", Moderator = "moderator";
}

/// <summary>Stamp змінюється разом із паролем чи роллю, і всі видані раніше cookie перестають діяти.</summary>
public record User(string Name, string Role, byte[] Salt, byte[] Hash, string Stamp);

/// <summary>Звідки прийшов запит. Local: через порт, який чує лише цей ПК.</summary>
public readonly record struct Origin(bool Local, IPAddress? Address)
{
    /// <summary>Один пристрій з IPv6 має цілу мережу /64, тому лічимо спроби на всю мережу.</summary>
    public string Key
    {
        get
        {
            if (Address is null) return "?";
            var ip = Address.IsIPv4MappedToIPv6 ? Address.MapToIPv4() : Address;
            return ip.GetAddressBytes() is { Length: 16 } b ? Convert.ToHexString(b, 0, 8) : ip.ToString();
        }
    }

    public string Text => Address is null ? "" : (Address.IsIPv4MappedToIPv6 ? Address.MapToIPv4() : Address).ToString();
}

public record LoginEntry(DateTime Time, bool Local, string Address, string Name, bool Ok);

/// <summary>Користувачі панелі. Зберігаються лише хеші паролів.</summary>
public partial class UserStore
{
    public const int MinPassword = 8, MinRemotePassword = 12, MaxPassword = 200;
    const int Iterations = 600_000, KeepLogins = 100;

    record Saved(List<User>? Users, byte[]? Salt, byte[]? Hash); // Salt і Hash поруч: файл версій до 1.1, один пароль на всю панель

    readonly string _path, _loginsPath;
    readonly Lock _lock = new();
    // Окремі черги, щоб чужі спроби не займали вхід власника на цьому ПК.
    readonly SemaphoreSlim _localGate = new(1, 1), _remoteGate = new(1, 1);
    readonly Dictionary<string, Failures> _failures = [];
    readonly Dictionary<string, CancellationTokenSource> _sessions = [];
    readonly byte[] _noSalt = RandomNumberGenerator.GetBytes(16);
    List<User> _users;
    List<LoginEntry> _logins;

    record struct Failures(int Count, DateTime Until);

    public Func<DateTime> Now { get; init; } = () => DateTime.UtcNow;

    public UserStore(ConfigStore store)
    {
        _path = Path.Combine(store.Root, "auth.json");
        _loginsPath = Path.Combine(store.Root, "logins.json");
        _users = Load();
        try { _logins = File.Exists(_loginsPath) ? JsonSerializer.Deserialize<List<LoginEntry>>(File.ReadAllText(_loginsPath)) ?? [] : []; }
        catch (JsonException) { _logins = []; }
    }

    List<User> Load()
    {
        if (!File.Exists(_path)) return [];
        // Пошкоджений файл не можна вважати відсутнім: тоді новий пароль створив би будь-хто.
        var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path));
        if (saved is { Users: { Count: > 0 } users } && users.Any(u => u.Role == Roles.Admin)) return users;
        if (saved is { Salt: { Length: > 0 } salt, Hash: { Length: > 0 } hash })
            return [new("admin", Roles.Admin, salt, hash, Convert.ToHexString(SHA256.HashData(hash)))];
        throw new InvalidDataException($"Пошкоджений файл {_path}");
    }

    public bool Configured { get { lock (_lock) return _users.Count > 0; } }
    public List<User> All { get { lock (_lock) return [.. _users]; } }
    public List<LoginEntry> Logins { get { lock (_lock) return [.. _logins]; } }
    public User? Find(string? name) { lock (_lock) return _users.Find(u => Same(u.Name, name)); }

    /// <summary>Чинний користувач цієї cookie або null, якщо пароль чи роль відтоді змінилися.</summary>
    public User? Session(string? name, string? stamp) => stamp is not null && Find(name) is { } u && u.Stamp == stamp ? u : null;

    /// <summary>Спрацьовує, коли вхід перестав діяти: довгі запити (консоль) треба обірвати одразу.</summary>
    public CancellationToken Revoked(User user)
    {
        lock (_lock)
        {
            if (Session(user.Name, user.Stamp) is null) return new CancellationToken(true);
            if (!_sessions.TryGetValue(user.Stamp, out var c)) _sessions[user.Stamp] = c = new();
            return c.Token;
        }
    }

    static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    // ---- Зміни ----

    public User Setup(string? password) => Change(users =>
    {
        if (users.Count > 0) throw new PanelException("Пароль уже встановлено.");
        return (Make("admin", Roles.Admin, password, MinPassword), null);
    });

    public User Create(string? name, string? role, string? password)
    {
        name = (name ?? "").Trim().Normalize();
        if (!NamePattern().IsMatch(name)) throw new PanelException("Імʼя: до 32 літер, цифр, крапок, дефісів чи підкреслень, без пробілів.");
        return Change(users => users.Any(u => Same(u.Name, name))
            ? throw new PanelException("Користувач із таким імʼям уже є.")
            : (Make(name, Role(role), password, MinRemotePassword), null));
    }

    public User SetPassword(string name, string? password) => Replace(name, u => Make(u.Name, u.Role, password, MinRemotePassword));
    public User SetRole(string name, string? role) => Replace(name, u => u with { Role = Role(role), Stamp = NewStamp() });
    public User SignOutEverywhere(string name) => Replace(name, u => u with { Stamp = NewStamp() });
    public void Delete(string name) => Replace(name, _ => null);

    User Replace(string name, Func<User, User?> change) => Change(users =>
    {
        var old = users.Find(u => Same(u.Name, name)) ?? throw new PanelException("Такого користувача немає.");
        return (change(old), old);
    });

    User Change(Func<List<User>, (User? New, User? Old)> change)
    {
        lock (_lock)
        {
            var (added, old) = change(_users);
            var users = _users.Where(u => u != old).ToList();
            if (added is not null) users.Insert(old is null ? users.Count : _users.IndexOf(old), added);
            if (!users.Any(u => u.Role == Roles.Admin)) throw new PanelException("Має лишитися хоча б один адміністратор.");
            WriteSafely(_path, new Saved(users, null, null));
            _users = users;
            if (old is not null && _sessions.Remove(old.Stamp, out var session)) _ = session.CancelAsync();
            return added ?? old!;
        }
    }

    static void WriteSafely<T>(string path, T value)
    {
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value));
        File.Move(path + ".tmp", path, true);
    }

    static string Role(string? role) => role is Roles.Admin or Roles.Moderator ? role : throw new PanelException("Невідома роль.");

    static User Make(string name, string role, string? password, int min)
    {
        if (password is null || password.Length < min) throw new PanelException($"Пароль має містити щонайменше {min} символів.");
        if (password.Length > MaxPassword) throw new PanelException($"Пароль: не більше {MaxPassword} символів.");
        var salt = RandomNumberGenerator.GetBytes(16);
        return new(name, role, salt, Hash(password, salt), NewStamp());
    }

    static byte[] Hash(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);

    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N}._-]{0,31}\z")]
    private static partial Regex NamePattern();

    // ---- Вхід ----

    /// <summary>Перевіряє пароль. Без імені можна ввійти лише на цьому ПК і лише коли користувач один.</summary>
    public async Task<User> VerifyAsync(string? name, string? password, Origin from)
    {
        password ??= "";
        name = (name ?? "").Trim().Normalize();
        if (password.Length > MaxPassword || name.Length > 32) throw new PanelException("Неправильне імʼя або пароль.");
        if (!Configured) throw new PanelException("Спершу створіть пароль.");
        if (name == "")
        {
            if (!from.Local || All is not [var only]) throw new PanelException("Вкажіть імʼя.");
            name = only.Name;
        }
        // Нічого не каже про сам обліковий запис, зате короткий пароль неможливо підібрати здалеку.
        if (!from.Local && password.Length < MinRemotePassword)
            throw new PanelException($"З іншого пристрою можна ввійти лише з паролем від {MinRemotePassword} символів. Змініть пароль на ПК, де працює панель.");

        var gate = from.Local ? _localGate : _remoteGate;
        if (!await gate.WaitAsync(TimeSpan.FromSeconds(10))) throw new PanelException("Забагато спроб. Спробуйте пізніше.");
        try
        {
            ThrowIfBlocked(name, from);
            var user = Find(name);
            var ok = CryptographicOperations.FixedTimeEquals(
                await Task.Run(() => Hash(password, user?.Salt ?? _noSalt)), user?.Hash ?? new byte[32]) && user is not null;
            Record(name, from, ok);
            // Замість невідомого імені могли випадково ввести пароль, тому в журнал воно не потрапляє.
            Log(new(DateTime.Now, from.Local, from.Text, user?.Name ?? "", ok));
            return ok ? user! : throw new PanelException("Неправильне імʼя або пароль.");
        }
        finally { gate.Release(); }
    }

    // Лічильники для цього ПК і для мережі окремі: чужі спроби не замикають власника за його ПК.
    static (string Key, int Limit, TimeSpan Block)[] Counters(string name, Origin from) => from.Local
        ? [("local", 5, TimeSpan.FromSeconds(30))]
        : [("address " + from.Key, 5, TimeSpan.FromMinutes(15)), ("name " + name.ToUpperInvariant(), 20, TimeSpan.FromMinutes(15))];

    void ThrowIfBlocked(string name, Origin from)
    {
        lock (_lock)
            foreach (var (key, limit, _) in Counters(name, from))
                if (_failures.TryGetValue(key, out var f) && f.Count >= limit && f.Until > Now())
                    throw new PanelException($"Забагато спроб. Зачекайте {Math.Ceiling((f.Until - Now()).TotalSeconds)} с.");
    }

    void Record(string name, Origin from, bool ok)
    {
        lock (_lock)
        {
            if (_failures.Count > 1000)
                foreach (var old in _failures.Where(f => f.Value.Until <= Now()).Select(f => f.Key).ToList()) _failures.Remove(old);
            foreach (var (key, _, block) in Counters(name, from))
            {
                // Вдалий вхід не обнуляє лічильник адреси: інакше зі своїм паролем можна було б без кінця підбирати чужий.
                if (ok) { if (!key.StartsWith("address ")) _failures.Remove(key); continue; }
                var count = _failures.TryGetValue(key, out var f) && f.Until > Now() ? f.Count + 1 : 1;
                _failures[key] = new(count, Now() + block);
            }
        }
    }

    void Log(LoginEntry entry)
    {
        lock (_lock)
        {
            _logins.Insert(0, entry);
            if (_logins.Count > KeepLogins) _logins.RemoveRange(KeepLogins, _logins.Count - KeepLogins);
            try { WriteSafely(_loginsPath, _logins); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* журнал не має заважати входу */ }
        }
    }
}
