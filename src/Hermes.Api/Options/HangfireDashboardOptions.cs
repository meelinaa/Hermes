using System.ComponentModel.DataAnnotations;

namespace Hermes.Api.Options;

/// <summary>
/// Options for the Hangfire dashboard at <see cref="PATH"/>. In development, it is available from this computer without a
/// password. Elsewhere, it is off until a password is set.
/// </summary>
public sealed class HangfireDashboardOptions : IValidatableObject
{
    /// <summary>
    /// Configuration section name in appsettings.json.
    /// </summary>
    public const string SECTION_NAME = "HangfireDashboard";

    /// <summary>
    /// Address of the dashboard.
    /// </summary>
    public const string PATH = "/hangfire";

    /// <summary>
    /// Shorter passwords could be guessed, because the dashboard has no account that gets locked.
    /// </summary>
    public const int MIN_PASSWORD_LENGTH = 16;

    /// <summary>
    /// Turns the dashboard on. The browser asks for <see cref="UserName"/> and this password (HTTP Basic authentication).
    /// Empty: only available in development, and only from this computer.
    /// </summary>
    public string Password { get; set; } = "";

    /// <summary>
    /// The user name that goes with <see cref="Password"/>.
    /// </summary>
    [Required]
    public string UserName { get; set; } = "admin";

    /// <summary>
    /// Only shows the jobs. Nobody can start, delete, or repeat them in the dashboard, e.g. in a demo.
    /// </summary>
    public bool ReadOnly { get; set; }

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Password.Length > 0 && Password.Length < MIN_PASSWORD_LENGTH)
        {
            yield return new ValidationResult(
                $"HangfireDashboard:Password must have at least {MIN_PASSWORD_LENGTH} characters.", [nameof(Password)]);
        }

        // HTTP Basic authentication separates the user name from the password with the first colon.
        if (UserName.Contains(':', StringComparison.Ordinal))
        {
            yield return new ValidationResult("HangfireDashboard:UserName must not contain a colon.", [nameof(UserName)]);
        }
    }
}
