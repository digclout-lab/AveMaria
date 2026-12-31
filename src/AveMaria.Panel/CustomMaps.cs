namespace AveMaria.Panel;

/// <summary>Власні карти за посиланням.</summary>
public static class CustomMapsFeature
{
    public static IServiceCollection AddCustomMaps(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapCustomMaps(this RouteGroupBuilder api) => api;
}
