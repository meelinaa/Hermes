namespace Hermes.Api.Hosting.Support.HealthChecks;

/// <summary>
/// Writes the answer of <c>/health/ready</c>.
/// </summary>
internal static class HealthReportWriter
{
    /// <summary>Indented, so the health report is easy to read. Created once, because creating options is expensive.</summary>
    private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    /// <summary>
    /// Writes the status of all checks as JSON.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="report">The results of the checks.</param>
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        HealthReportResponse response = new(
            report.Status.ToString(),
            [.. report.Entries.Select(entry => new HealthCheckEntryResponse(entry.Key, entry.Value.Status.ToString(), entry.Value.Description))],
            report.TotalDuration);

        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(JsonSerializer.Serialize(response, _json));
    }
}
