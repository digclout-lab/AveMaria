using System.Security.Cryptography;
using System.Text.Json;

namespace AveMaria.Panel;

/// <summary>Один пароль на всю панель. Зберігається лише його хеш.</summary>
public class PasswordStore(ConfigStore store)
{
    const int Iterations = 600_000;
    record Saved(byte[] Salt, byte[] Hash);
    readonly string _path = Path.Combine(store.Root, "auth.json");
    readonly SemaphoreSlim _lock = new(1, 1);
    int _failures;
    DateTime _lockedUntil;

    public bool Configured => File.Exists(_path);

    public async Task SetupAsync(string password)
    {
        await _lock.WaitAsync();
        try
        {
            if (Configured) throw new PanelException("Пароль уже встановлено.");
            if (password.Length < 8) throw new PanelException("Пароль має містити щонайменше 8 символів.");
            var salt = RandomNumberGenerator.GetBytes(16);
            await File.WriteAllTextAsync(_path, JsonSerializer.Serialize(new Saved(salt, Hash(password, salt))));
        }
        finally { _lock.Release(); }
    }

    public async Task VerifyAsync(string password)
    {
        await _lock.WaitAsync();
        try
        {
            if (!Configured) throw new PanelException("Спершу створіть пароль.");
            if (DateTime.UtcNow < _lockedUntil) throw new PanelException("Забагато спроб. Зачекайте 30 секунд.");
            var saved = JsonSerializer.Deserialize<Saved>(await File.ReadAllTextAsync(_path))!;
            if (CryptographicOperations.FixedTimeEquals(Hash(password, saved.Salt), saved.Hash)) { _failures = 0; return; }
            if (++_failures >= 5) (_failures, _lockedUntil) = (0, DateTime.UtcNow.AddSeconds(30));
            throw new PanelException("Неправильний пароль.");
        }
        finally { _lock.Release(); }
    }

    static byte[] Hash(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
}
