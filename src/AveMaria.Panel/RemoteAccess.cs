namespace AveMaria.Panel;

/// <summary>Позначає запит, дозволений модератору. Без позначки запит лише для адміністратора.</summary>
public sealed class ModeratorAllowed;

public static class ModeratorExtensions
{
    public static T AllowModerator<T>(this T builder) where T : IEndpointConventionBuilder => builder.WithMetadata(new ModeratorAllowed());
}

/// <summary>Доступ з інших пристроїв, користувачі й ролі.</summary>
public static class RemoteAccessFeature
{
    public static IServiceCollection AddRemoteAccess(this IServiceCollection services) => services;

    public static RouteGroupBuilder MapRemoteAccess(this RouteGroupBuilder api) => api;
}
