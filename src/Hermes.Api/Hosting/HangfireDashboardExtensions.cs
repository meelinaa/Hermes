using Hangfire;
using Hangfire.Dashboard;
using Hermes.Api.Options;
using Microsoft.Extensions.Options;
using Serilog;

namespace Hermes.Api.Hosting;

/// <summary>
/// The Hangfire dashboard shows the jobs of the API and the worker, because both use the same storage.
/// </summary>
public static class HangfireDashboardExtensions
{
    /// <summary>
    /// Rate limit of the dashboard. It is generous, because the open dashboard asks for new numbers every two seconds.
    /// </summary>
    public const string RATE_LIMIT_POLICY = "HangfireDashboardPolicy";

    /// <summary>
    /// Registers the options of the dashboard and the protection of its actions.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesHangfireDashboard(this IServiceCollection services)
    {
        services.AddOptions<HangfireDashboardOptions>()
            .BindConfiguration(HangfireDashboardOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // If this service exists, Hangfire checks a token for every action in the dashboard. Otherwise, another website
        // could start or delete jobs: browsers send the password of HTTP Basic authentication automatically (CSRF).
        services.AddAntiforgery();
        return services;
    }

    /// <summary>
    /// Offers the dashboard at <see cref="HangfireDashboardOptions.PATH"/>, if <see cref="ChooseAccess"/> allows it.
    /// </summary>
    /// <param name="app">The API.</param>
    public static void MapHermesHangfireDashboard(this WebApplication app)
    {
        HangfireDashboardOptions options = app.Services.GetRequiredService<IOptions<HangfireDashboardOptions>>().Value;
        IDashboardAuthorizationFilter? access = ChooseAccess(options, app.Environment.IsDevelopment());
        if (access is null)
        {
            Log.Information("The Hangfire dashboard is off. Set HangfireDashboard:Password to turn it on.");
            return;
        }

        app.MapHangfireDashboard(HangfireDashboardOptions.PATH, new DashboardOptions
        {
            Authorization = [access],
            DashboardTitle = "Hermes Jobs",
            // The API has no start page that the dashboard could link to.
            AppPath = null,
            // Would show the address and the name of the database.
            DisplayStorageConnectionString = false,
            IsReadOnlyFunc = _ => options.ReadOnly,
        }).RequireRateLimiting(RATE_LIMIT_POLICY);
    }

    /// <summary>
    /// With a password, everybody who knows it may use the dashboard. Without one, it is only available in development,
    /// and only from this computer. Otherwise, it is off.
    /// </summary>
    /// <param name="options">The options of the dashboard.</param>
    /// <param name="isDevelopment">Whether the API runs in development.</param>
    /// <returns>The check for each request, or <see langword="null"/> if the dashboard is off.</returns>
    internal static IDashboardAuthorizationFilter? ChooseAccess(HangfireDashboardOptions options, bool isDevelopment)
    {
        if (options.Password.Length > 0)
            return new HangfireDashboardPasswordFilter(options.UserName, options.Password);

        return isDevelopment ? new LocalRequestsOnlyAuthorizationFilter() : null;
    }
}
