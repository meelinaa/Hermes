using System.ComponentModel.DataAnnotations;

namespace Hermes.WebFrontend.Session;

/// <summary>
/// Settings for the sessions of visitors.
/// </summary>
public sealed class SessionOptions
{
    public const string SECTION_NAME = "Session";

    /// <summary>
    /// After this many days without any activity, visitors have to sign in again.
    /// </summary>
    [Range(1, 365)]
    public int IdleTimeoutDays { get; set; } = 7;
}
