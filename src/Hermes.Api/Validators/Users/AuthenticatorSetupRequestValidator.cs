namespace Hermes.Api.Validators.Users;

/// <summary>
/// Validates <see cref="AuthenticatorSetupRequestDto"/>.
/// </summary>
public sealed class AuthenticatorSetupRequestValidator : AbstractValidator<AuthenticatorSetupRequestDto>
{
    /// <summary>
    /// Requires the password.
    /// </summary>
    public AuthenticatorSetupRequestValidator() => RuleFor(request => request.CurrentPassword).NotEmpty();
}
