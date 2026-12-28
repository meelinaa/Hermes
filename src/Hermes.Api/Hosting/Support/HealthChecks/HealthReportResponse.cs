namespace Hermes.Api.Hosting.Support.HealthChecks;

/// <summary>
/// The answer of <c>/health/ready</c>: the overall status, each check, and how long they took together.
/// </summary>
/// <param name="Status">The overall status, e.g. "Healthy".</param>
/// <param name="Checks">The single checks.</param>
/// <param name="Duration">How long all checks took.</param>
internal sealed record HealthReportResponse(string Status, IReadOnlyList<HealthCheckEntryResponse> Checks, TimeSpan Duration);
