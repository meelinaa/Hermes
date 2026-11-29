using System.Security.Claims;
using System.Text;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Hermes.Api.Authorization;
using Hermes.Api.Constants;
using Hermes.Application.Options.Auth;
using Hermes.Infrastructure.Adapters.Outbound.Security;

namespace Hermes.Api.Hosting;

/// <summary>
/// Extension methods for configuring JWT bearer authentication schemes and custom authorization policies in DI.
/// </summary>
public static class JwtAuthenticationExtensions
{
    /// <summary>
    /// Configures JWT bearer authentication parameters, registers token issuer services, and sets up route authorization policies.
    /// </summary>
    /// <param name="services">The service collection instance.</param>
    /// <returns>The updated service collection instance.</returns>
    public static IServiceCollection AddHermesJwtAuthentication(this IServiceCollection services)
    {
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .RejectPublishedSigningKey($"{JwtOptions.SECTION_NAME}:{nameof(JwtOptions.SigningKey)}", options => options.SigningKey)
            .ValidateOnStart();

        services.AddSingleton<IAuthorizationHandler, RouteUserMatchesClaimHandler>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((options, jwt) =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Value.SigningKey)),
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Value.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Value.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(1),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    NameClaimType = ClaimTypes.NameIdentifier,
                };
            });

        services.AddAuthorization(options =>
        {
            options.AddPolicy(HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_USER_ID, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.AddRequirements(new RouteUserMatchesClaimPolicy("userId"));
            });
            options.AddPolicy(HermesAuthorizationPolicyConstants.OWN_USER_ROUTE_ID, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.AddRequirements(new RouteUserMatchesClaimPolicy("id"));
            });
        });
        return services;
    }
}
