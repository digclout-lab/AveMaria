namespace AveMaria.Panel;

/// <summary>Гравці онлайн, бани, права.</summary>
public static class PlayersFeature
{
    public static IServiceCollection AddPlayers(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapPlayers(this RouteGroupBuilder api) => api;
}
