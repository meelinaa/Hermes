namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the access rules: what may this user do?
/// </summary>
public static class AuthorizationServiceCollectionExtensions
{
    /// <summary>
    /// Adds the rules that let users only access their own data. They compare the user in the token with the one in the address.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesAuthorization(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IAuthorizationHandler, RouteUserMatchesClaimHandler>();

        return services.AddAuthorization(options =>
        {
            options.AddPolicy(HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_USER_ID, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new RouteUserMatchesClaimPolicy("userId")));
            options.AddPolicy(HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new RouteUserMatchesClaimPolicy("id")));
        });
    }
}
