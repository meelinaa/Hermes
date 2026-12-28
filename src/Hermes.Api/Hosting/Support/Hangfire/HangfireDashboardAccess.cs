namespace Hermes.Api.Hosting.Support.Hangfire;

/// <summary>
/// Decides who may use the Hangfire dashboard.
/// </summary>
internal static class HangfireDashboardAccess
{
    /// <summary>
    /// With a password, everybody who knows it may use the dashboard. Without one, it is only available in development,
    /// and only from this computer. Otherwise, it is off.
    /// </summary>
    /// <param name="options">The options of the dashboard.</param>
    /// <param name="isDevelopment">Whether the API runs in development.</param>
    /// <returns>The check for each request, or <see langword="null"/> if the dashboard is off.</returns>
    public static IDashboardAuthorizationFilter? Choose(HangfireDashboardOptions options, bool isDevelopment)
    {
        if (options.Password.Length > 0)
            return new HangfireDashboardPasswordFilter(options.UserName, options.Password);

        return isDevelopment ? new LocalRequestsOnlyAuthorizationFilter() : null;
    }
}
