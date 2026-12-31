namespace AveMaria.Panel;

/// <summary>Оновлення Rust і uMod за розкладом.</summary>
public static class AutoUpdateFeature
{
    public static IServiceCollection AddAutoUpdate(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapAutoUpdate(this RouteGroupBuilder api) => api;
}
