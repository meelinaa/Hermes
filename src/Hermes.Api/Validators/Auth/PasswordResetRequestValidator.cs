using FluentValidation;
using Hermes.Application.DTOs.Login;

namespace Hermes.Api.Validators.Auth;

/// <summary>
/// Validates a new password from a link in a mail. The secret has 43 characters (32 bytes, Base64Url).
/// </summary>
public sealed class PasswordResetRequestValidator : AbstractValidator<PasswordResetRequestDto>
{
    /// <summary>The length of the secret in the link.</summary>
    public const int TOKEN_LENGTH = 43;

    /// <summary>
    /// Initializes a new instance of the <see cref="PasswordResetRequestValidator"/> class.
    /// </summary>
    public PasswordResetRequestValidator()
    {
        RuleFor(request => request.UserId).GreaterThan(0);
        RuleFor(request => request.Token)
            .NotEmpty()
            .Length(TOKEN_LENGTH)
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("Token contains invalid characters.");
        RuleFor(request => request.NewPassword).MustBeValidNewPassword("New password");
    }
}
