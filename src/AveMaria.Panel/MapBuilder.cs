namespace AveMaria.Panel;

/// <summary>Конструктор карти: налаштування генерації.</summary>
public static class MapBuilderFeature
{
    public static IServiceCollection AddMapBuilder(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapMapBuilder(this RouteGroupBuilder api) => api;
}
