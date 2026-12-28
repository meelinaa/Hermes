namespace Hermes.Api.Validators;

/// <summary>
/// Rules for new passwords. They do not apply to signing in, so existing passwords keep working.
/// </summary>
internal static class NewPasswordRules
{
    /// <summary>
    /// Checks a new password. Spaces at the start and end are part of it, but it must not consist only of spaces.
    /// </summary>
    /// <param name="rule">The rule for the password.</param>
    /// <param name="name">The name of the field for error messages, e.g. "Password".</param>
    public static IRuleBuilderOptions<T, string?> MustBeValidNewPassword<T>(this IRuleBuilder<T, string?> rule, string name) =>
        rule
            .NotEmpty().WithMessage($"{name} is required.")
            .MinimumLength(UserLimitConstants.MIN_PASSWORD_LENGTH).WithMessage($"{name} must be at least {UserLimitConstants.MIN_PASSWORD_LENGTH} characters.")
            .Must(password => Encoding.UTF8.GetByteCount(password ?? string.Empty) <= UserLimitConstants.MAX_PASSWORD_BYTES)
            .WithMessage($"{name} cannot exceed {UserLimitConstants.MAX_PASSWORD_BYTES} bytes. Umlauts and emojis have several bytes.");
}
