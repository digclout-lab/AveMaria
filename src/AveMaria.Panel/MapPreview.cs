namespace AveMaria.Panel;

/// <summary>Картинка карти за seed і розміром.</summary>
public static class MapPreviewFeature
{
    public static IServiceCollection AddMapPreview(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapMapPreview(this RouteGroupBuilder api) => api;
}
