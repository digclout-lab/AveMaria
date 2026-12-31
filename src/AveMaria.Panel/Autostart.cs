namespace AveMaria.Panel;

/// <summary>Запуск панелі разом із Windows і серверів разом із панеллю.</summary>
public static class AutostartFeature
{
    public static IServiceCollection AddAutostart(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapAutostart(this RouteGroupBuilder api) => api;
}
