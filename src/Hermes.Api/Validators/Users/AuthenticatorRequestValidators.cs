using FluentValidation;
using Hermes.Application.DTOs.Authenticator;

namespace Hermes.Api.Validators.Users;

/// <summary>
/// The limits of the requests for two-factor sign-in.
/// </summary>
public static class AuthenticatorRequestRules
{
    /// <summary>
    /// The longest code that is accepted: a recovery code has 16 characters and 3 dashes. Spaces are allowed as well, e.g.
    /// "123 456".
    /// </summary>
    public const int MAX_CODE_LENGTH = 32;
}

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

/// <summary>
/// Validates <see cref="AuthenticatorCodeRequestDto"/>.
/// </summary>
public sealed class AuthenticatorCodeRequestValidator : AbstractValidator<AuthenticatorCodeRequestDto>
{
    /// <summary>
    /// Requires a code of a sensible length.
    /// </summary>
    public AuthenticatorCodeRequestValidator() =>
        RuleFor(request => request.Code).NotEmpty().MaximumLength(AuthenticatorRequestRules.MAX_CODE_LENGTH);
}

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
        RuleFor(request => request.Code).NotEmpty().MaximumLength(AuthenticatorRequestRules.MAX_CODE_LENGTH);
    }
}
