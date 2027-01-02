namespace RustServerManager.Panel;

public static class Rules
{
    /// <summary>Карти, які є у грі. Barren, HapisIsland і SavasIsland з Rust прибрано: сервер із ними запускається без світу.</summary>
    public static readonly string[] Levels = ["Procedural Map", "CraggyIsland"];

    /// <summary>Перевіряє поля. Кидає PanelException з поясненням, що виправити.</summary>
    public static void Validate(ServerSettings s, IEnumerable<ServerSettings> others, int cpuCount, long totalRamMb)
    {
        Text(s.Name, "Назва", 100);
        if (string.IsNullOrWhiteSpace(s.Name)) throw new PanelException("Вкажіть назву сервера.");
        Text(s.Description, "Опис", 300);
        Range(s.WorldSize, 1000, 6000, "Розмір карти");
        Range(s.Seed, 0, int.MaxValue, "Seed");
        Range(s.MaxPlayers, 1, 500, "Кількість гравців");
        Range(s.SaveInterval, 60, 3600, "Інтервал збереження");
        if (!Levels.Contains(s.Level)) throw new PanelException("Невідомий тип карти.");
        CustomMaps.Validate(s);

        var ports = Ports(s);
        foreach (var (label, port) in ports) Range(port, 1024, 65535, label);
        if (ports.Select(p => p.Port).Distinct().Count() != ports.Length)
            throw new PanelException("Усі порти сервера мають бути різними.");
        foreach (var other in others)
            foreach (var (label, port) in ports)
                if (Ports(other).Any(p => p.Port == port))
                    throw new PanelException($"{label}: {port} уже зайнятий сервером «{other.Name}».");

        if (s.Cores is not { Length: > 0 }) throw new PanelException("Виберіть хоча б одне ядро.");
        if (s.Cores.Any(c => c < 0 || c >= cpuCount)) throw new PanelException("Вибрано ядро, якого немає на цьому ПК.");
        if (s.MemoryMb < 2048 || s.MemoryMb > totalRamMb)
            throw new PanelException($"Памʼять має бути від 2048 до {totalRamMb} МБ.");
    }

    /// <summary>Некритичні зауваження щодо ресурсів.</summary>
    public static List<string> Warnings(ServerSettings s, IEnumerable<ServerSettings> others, long totalRamMb)
    {
        var result = new List<string>();
        var all = others.ToList();
        foreach (var o in all)
        {
            var shared = s.Cores.Intersect(o.Cores).Order().ToArray();
            if (shared.Length > 0)
                result.Add($"{(shared.Length == 1 ? "Ядро" : "Ядра")} {string.Join(", ", shared)} також віддано серверу «{o.Name}».");
        }
        long sum = s.MemoryMb + all.Sum(o => (long)o.MemoryMb);
        if (sum > totalRamMb - 4096)
            result.Add($"Разом сервери можуть зайняти {sum / 1024.0:0.#} ГБ із {totalRamMb / 1024.0:0.#} ГБ. Залиште щонайменше 4 ГБ для Windows.");
        if (s.MemoryMb < 8192)
            result.Add("Менше 8 ГБ може не вистачити для запуску. Якщо сервер перевищить ліміт, він аварійно завершиться.");
        return result;
    }

    public static ulong AffinityMask(IEnumerable<int> cores) => cores.Aggregate(0UL, (m, c) => m | 1UL << c);

    public static (string Label, int Port)[] Ports(ServerSettings s) =>
    [
        ("Порт гри", s.GamePort), ("Порт запитів", s.QueryPort),
        ("Порт RCON", s.RconPort), ("Порт Rust+", s.AppPort)
    ];

    static void Range(int value, int min, int max, string label)
    {
        if (value < min || value > max) throw new PanelException($"{label}: допустимо від {min} до {max}.");
    }

    static void Text(string? value, string label, int max)
    {
        if (value is null || value.Length > max) throw new PanelException($"{label}: не більше {max} символів.");
        if (value.Any(c => char.IsControl(c) || c == '"')) throw new PanelException($"{label}: без лапок \" і перенесень рядка.");
        // Rust сприймає аргумент із + або - на початку як окрему команду.
        if (value.StartsWith('+') || value.StartsWith('-')) throw new PanelException($"{label}: не може починатися з + або -.");
    }
}
