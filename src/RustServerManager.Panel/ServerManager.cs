using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace RustServerManager.Panel;

public sealed class ServerManager : IDisposable
{
    readonly ConfigStore _store;
    readonly SteamCmd _steam;
    readonly OxideService _oxide;
    readonly ConcurrentDictionary<string, ServerInstance> _servers = new();
    readonly Lock _editLock = new();
    readonly Timer _sampler;

    public History CpuHistory { get; } = new();

    public ServerManager(ConfigStore store, SteamCmd steam, OxideService oxide)
    {
        (_store, _steam, _oxide) = (store, steam, oxide);
        foreach (var c in store.LoadAll()) Add(c);
        _sampler = new Timer(_ => Sample(), null, TimeSpan.Zero, TimeSpan.FromSeconds(History.Seconds));
    }

    /// <summary>Події всіх серверів, див. ServerInstance.Event.</summary>
    public event Action<ServerInstance, string, string>? Event;

    ServerInstance Add(ServerConfig c)
    {
        var server = new ServerInstance(c, _store, _steam, _oxide);
        server.Event += (s, kind, text) => Event?.Invoke(s, kind, text);
        return _servers[c.Id] = server;
    }

    void Sample()
    {
        CpuHistory.Add(Machine.CpuPercent());
        foreach (var s in _servers.Values) s.CpuHistory.Add(s.CpuPercent);
    }

    public IEnumerable<ServerInstance> All => _servers.Values.OrderBy(s => s.Config.Settings.Name);
    public ServerInstance Get(string id) => _servers.TryGetValue(id, out var s) ? s : throw new PanelException("Такого сервера немає.");
    IEnumerable<ServerSettings> Others(string? id) => _servers.Values.Where(s => s.Config.Id != id).Select(s => s.Config.Settings);

    public ServerInstance Create(ServerSettings settings)
    {
        lock (_editLock)
        {
            Rules.Validate(settings, Others(null), Machine.CpuCount, Machine.TotalRamMb);
            var used = _servers.Values.Select(s => s.Config.Color).ToHashSet();
            var config = new ServerConfig
            {
                Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4)),
                RconPassword = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)),
                Settings = settings,
                Color = Enumerable.Range(0, 6).FirstOrDefault(i => !used.Contains(i), used.Count % 6)
            };
            _store.Save(config);
            return Add(config);
        }
    }

    public void Update(string id, ServerSettings settings)
    {
        lock (_editLock)
        {
            var server = Get(id);
            Rules.Validate(settings, Others(id), Machine.CpuCount, Machine.TotalRamMb);
            server.Update(c => c with { Settings = settings });
        }
    }

    public void Delete(string id, string confirmName)
    {
        var server = Get(id);
        if (confirmName != server.Config.Settings.Name) throw new PanelException("Назва не збігається.");
        server.DeleteFiles();
        _servers.TryRemove(id, out _);
        server.Dispose();
    }

    public List<string> Warnings(string? id, ServerSettings s) => Rules.Warnings(s, Others(id), Machine.TotalRamMb);

    /// <summary>Початкові значення: вільні порти, вільні ядра, випадкова карта.</summary>
    public ServerSettings Defaults()
    {
        var others = Others(null).ToList();
        var ports = others.SelectMany(Rules.Ports).Select(p => p.Port).ToHashSet();
        var first = 28015;
        while (Enumerable.Range(first, 4).Any(ports.Contains)) first += 10;
        var free = Enumerable.Range(0, Machine.CpuCount).Except(others.SelectMany(o => o.Cores)).ToArray();
        var want = Math.Max(1, Machine.CpuCount / 4);
        var available = Machine.TotalRamMb - 4096 - others.Sum(o => (long)o.MemoryMb);
        return new ServerSettings
        {
            GamePort = first, QueryPort = first + 1, RconPort = first + 2, AppPort = first + 3,
            Seed = RandomNumberGenerator.GetInt32(1, int.MaxValue),
            Cores = (free.Length > 0 ? free : Enumerable.Range(0, Machine.CpuCount)).Take(want).ToArray(),
            MemoryMb = (int)Math.Min(Machine.TotalRamMb, Math.Clamp(available / 1024 * 1024, 8192, 12288))
        };
    }

    public void Dispose() { _sampler.Dispose(); foreach (var s in _servers.Values) s.Dispose(); }
}
