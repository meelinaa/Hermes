using FluentValidation;
using Hermes.Api.Validators.Users;
using Hermes.Application.DTOs.Login;

namespace Hermes.Api.Validators.Auth;

/// <summary>
/// Validator for the <see cref="LoginRequestDto"/> to ensure login request inputs are valid.
/// </summary>
public sealed class LoginRequestValidator : AbstractValidator<LoginRequestDto>
{
    /// <summary>
    /// Initializes validation rules for email and password requirement checks.
    /// </summary>
    public LoginRequestValidator()
    {
        RuleFor(loginRequest => loginRequest.Email).NotEmpty();
        RuleFor(loginRequest => loginRequest.Password).NotEmpty();
        RuleFor(loginRequest => loginRequest.TwoFactorCode).MaximumLength(AuthenticatorRequestRules.MAX_CODE_LENGTH);
    }
}
