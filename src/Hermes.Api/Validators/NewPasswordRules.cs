using System.Text;
using FluentValidation;

namespace Hermes.Api.Validators;

/// <summary>
/// Rules for new passwords. They do not apply to signing in, so existing passwords keep working.
/// </summary>
internal static class NewPasswordRules
{
    private const int MIN_LENGTH = 8;

    /// <summary>
    /// BCrypt ignores everything after that, so any ending would be accepted when signing in. In UTF-8, an umlaut has two
    /// bytes and most emojis have four.
    /// </summary>
    private const int MAX_BYTES = 72;

    /// <summary>
    /// Checks a new password. Spaces at the start and end are part of it, but it must not consist only of spaces.
    /// </summary>
    /// <param name="rule">The rule for the password.</param>
    /// <param name="name">The name of the field for error messages, e.g. "Password".</param>
    public static IRuleBuilderOptions<T, string?> MustBeValidNewPassword<T>(this IRuleBuilder<T, string?> rule, string name) =>
        rule
            .NotEmpty().WithMessage($"{name} is required.")
            .MinimumLength(MIN_LENGTH).WithMessage($"{name} must be at least {MIN_LENGTH} characters.")
            .Must(password => Encoding.UTF8.GetByteCount(password ?? string.Empty) <= MAX_BYTES)
            .WithMessage($"{name} cannot exceed {MAX_BYTES} bytes. Umlauts and emojis have several bytes.");
}
