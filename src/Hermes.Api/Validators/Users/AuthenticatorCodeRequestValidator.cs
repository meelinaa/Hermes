namespace Hermes.Api.Validators.Users;

/// <summary>
/// Validates <see cref="AuthenticatorCodeRequestDto"/>.
/// </summary>
public sealed class AuthenticatorCodeRequestValidator : AbstractValidator<AuthenticatorCodeRequestDto>
{
    /// <summary>
    /// Requires a code of a sensible length.
    /// </summary>
    public AuthenticatorCodeRequestValidator() =>
        RuleFor(request => request.Code).NotEmpty().MaximumLength(UserLimitConstants.MAX_TWO_FACTOR_CODE_LENGTH);
}
