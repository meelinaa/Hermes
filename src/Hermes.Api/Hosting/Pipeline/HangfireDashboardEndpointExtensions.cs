namespace Hermes.Api.Hosting.Pipeline;

/// <summary>
/// The address of the Hangfire dashboard. It shows the jobs of the API and the worker, because both use the same storage.
/// </summary>
public static class HangfireDashboardEndpointExtensions
{
    /// <summary>
    /// Offers the dashboard at <see cref="HangfireDashboardOptions.PATH"/>, if <see cref="HangfireDashboardAccess"/> allows it.
    /// </summary>
    /// <param name="app">The API.</param>
    public static void MapHermesHangfireDashboard(this WebApplication app)
    {
        HangfireDashboardOptions options = app.Services.GetRequiredService<IOptions<HangfireDashboardOptions>>().Value;
        IDashboardAuthorizationFilter? access = HangfireDashboardAccess.Choose(options, app.Environment.IsDevelopment());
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
        }).RequireRateLimiting(RateLimitPolicyConstants.HANGFIRE_DASHBOARD);
    }
}
