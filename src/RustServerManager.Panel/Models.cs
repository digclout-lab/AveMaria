namespace RustServerManager.Panel;

/// <summary>Помилка, текст якої можна показати людині.</summary>
public class PanelException(string message) : Exception(message);

/// <summary>Файли сервера пошкоджено або неповні, запускати його не можна.</summary>
public class BrokenInstallException(string message) : PanelException(message);

public enum ServerState { NotInstalled, Installing, Stopped, Starting, Running, Stopping }

/// <summary>Поля, які людина змінює у формі.</summary>
public record ServerSettings
{
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public int GamePort { get; init; } = 28015;
    public int QueryPort { get; init; } = 28016;
    public int RconPort { get; init; } = 28017;
    public int AppPort { get; init; } = 28018;
    public string Level { get; init; } = "Procedural Map";
    public int Seed { get; init; } = 1;
    public int WorldSize { get; init; } = 3500;
    public int MaxPlayers { get; init; } = 50;
    public int SaveInterval { get; init; } = 300;
    public int[] Cores { get; init; } = [];
    public int MemoryMb { get; init; } = 12288;
    public bool AutoRestart { get; init; } = true;
    /// <summary>Посилання на власну карту .map. Порожнє: карту генерує гра.</summary>
    public string LevelUrl { get; init; } = "";
}

/// <summary>Усе, що зберігається на диску для одного сервера.</summary>
public record ServerConfig
{
    public required string Id { get; init; }
    public required string RconPassword { get; init; }
    public ServerSettings Settings { get; init; } = new();
    public int Color { get; init; }
    public bool Installed { get; init; }
    public string? OxideVersion { get; init; }
    /// <summary>Запускати сервер разом із панеллю.</summary>
    public bool AutoStart { get; init; }
    public int? Pid { get; init; }
    public long PidStarted { get; init; }
}

public record ConsoleLine(long Seq, DateTime Time, string Kind, string Text);
