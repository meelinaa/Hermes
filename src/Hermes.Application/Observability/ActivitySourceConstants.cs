namespace Hermes.Application.Observability;

/// <summary>
/// The names of the sources of traces. The API and the worker export the same ones.
/// </summary>
public static class ActivitySourceConstants
{
    /// <summary>The spans of the jobs, which the worker creates.</summary>
    public const string HANGFIRE = "Hermes.Hangfire";
}
