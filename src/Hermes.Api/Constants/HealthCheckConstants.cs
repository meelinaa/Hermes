namespace Hermes.Api.Constants;

/// <summary>
/// Tags and addresses of the health checks.
/// </summary>
public static class HealthCheckConstants
{
    /// <summary>Checks with this tag decide whether the API can answer requests.</summary>
    public const string READY_TAG = "ready";

    /// <summary>Whether the process is running. Does not run any check.</summary>
    public const string LIVE_PATH = "/health/live";

    /// <summary>Whether the API can answer requests, e.g. because it reaches the database.</summary>
    public const string READY_PATH = "/health/ready";
}
