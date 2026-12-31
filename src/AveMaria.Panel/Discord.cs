namespace AveMaria.Panel;

/// <summary>Сповіщення в Discord.</summary>
public static class DiscordFeature
{
    public static IServiceCollection AddDiscord(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapDiscord(this RouteGroupBuilder api) => api;
}
