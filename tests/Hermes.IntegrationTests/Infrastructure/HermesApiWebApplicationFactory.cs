using Hermes.Api;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>Full API in memory; <see cref="IWebHostBuilder.UseSetting"/> runs before DI so tests override connection/JWT.</summary>
public sealed class HermesApiWebApplicationFactory(string connectionString) : WebApplicationFactory<ApiWebApplicationMarker>
{
    /// <summary>
    /// The lowest work factor of BCrypt. It is slow on purpose, so the tests would otherwise take much longer. The unit
    /// tests check the real one.
    /// </summary>
    public const int WORK_FACTOR = 4;

    /// <summary>What runs around all requests of the API, e.g. additional checks.</summary>
    public IList<IStartupFilter> StartupFilters { get; } = [];

    private readonly string _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        builder.UseSetting("ConnectionStrings:Hangfire", _connectionString);

        builder.UseSetting("Jwt:Issuer", IntegrationTestAuthOptions.JWT_ISSUER);
        builder.UseSetting("Jwt:Audience", IntegrationTestAuthOptions.JWT_AUDIENCE);
        builder.UseSetting("Jwt:SigningKey", IntegrationTestAuthOptions.JWT_SIGNING_KEY);
        builder.UseSetting("Jwt:AccessTokenMinutes", "60");
        builder.UseSetting("Jwt:RefreshTokenDays", "14");
        builder.UseSetting("Unsubscribe:SigningKey", IntegrationTestAuthOptions.UNSUBSCRIBE_SIGNING_KEY);
        builder.UseSetting("RateLimiting:Enabled", "false");
        builder.UseSetting("OpenTelemetry:Enabled", "false");

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IPasswordHasher>(new BCryptPasswordHasher(WORK_FACTOR));
            foreach (IStartupFilter filter in StartupFilters)
                services.AddSingleton(filter);
        });
    }
}
