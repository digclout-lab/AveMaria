namespace AveMaria.Panel;

public record BackupInfo(string File, DateTime Created, long Size, string Reason);

public class BackupService
{
    /// <summary>Робить копію. Працює і на запущеному, і на зупиненому сервері, зокрема всередині WhileStoppedAsync.</summary>
    public virtual Task<BackupInfo> CreateAsync(ServerInstance server, string reason, CancellationToken ct) => throw new PanelException("Копії ще не готові.");
}

/// <summary>Резервні копії світу, налаштувань, плагінів і модів.</summary>
public static class BackupsFeature
{
    public static IServiceCollection AddBackups(this IServiceCollection services) => services.AddSingleton<BackupService>();

    public static RouteGroupBuilder MapBackups(this RouteGroupBuilder api) => api;
}
