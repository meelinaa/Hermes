namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the check of the access tokens (JWT): who sends the request?
/// </summary>
public static class AuthenticationServiceCollectionExtensions
{
    /// <summary>
    /// Accepts access tokens that this API signed and that have not expired.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesAuthentication(this IServiceCollection services)
    {
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .RejectPublishedSigningKey($"{JwtOptions.SECTION_NAME}:{nameof(JwtOptions.SigningKey)}", options => options.SigningKey)
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((options, jwt) => options.TokenValidationParameters = new TokenValidationParameters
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
            });
        return services;
    }
}
