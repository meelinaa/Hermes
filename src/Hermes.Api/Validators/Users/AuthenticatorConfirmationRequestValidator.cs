namespace Hermes.Api.Validators.Users;

/// <summary>
/// Validates <see cref="AuthenticatorConfirmationRequestDto"/>.
/// </summary>
public sealed class AuthenticatorConfirmationRequestValidator : AbstractValidator<AuthenticatorConfirmationRequestDto>
{
    /// <summary>
    /// Requires the password and a code of a sensible length.
    /// </summary>
    public AuthenticatorConfirmationRequestValidator()
    {
        RuleFor(request => request.CurrentPassword).NotEmpty();
        RuleFor(request => request.Code).NotEmpty().MaximumLength(UserLimitConstants.MAX_TWO_FACTOR_CODE_LENGTH);
    }
}
