namespace AveMaria.Panel;

/// <summary>Групи й дозволи uMod.</summary>
public static class OxidePermissionsFeature
{
    public static IServiceCollection AddOxidePermissions(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapOxidePermissions(this RouteGroupBuilder api) => api;
}
