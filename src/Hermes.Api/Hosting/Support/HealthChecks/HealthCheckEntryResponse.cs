namespace Hermes.Api.Hosting.Support.HealthChecks;

/// <summary>
/// One check in the answer of <c>/health/ready</c>.
/// </summary>
/// <param name="Component">The name of the check, e.g. "database".</param>
/// <param name="Status">Its status, e.g. "Healthy".</param>
/// <param name="Description">Why it has this status, if the check says so.</param>
internal sealed record HealthCheckEntryResponse(string Component, string Status, string? Description);
