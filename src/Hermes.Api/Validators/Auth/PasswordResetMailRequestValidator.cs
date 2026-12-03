using FluentValidation;
using Hermes.Application.DTOs.Login;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;

namespace Hermes.Api.Validators.Auth;

/// <summary>
/// Validates the request for a link for a new password. A malformed address cannot have an account, so rejecting it does not
/// tell anything about accounts.
/// </summary>
public sealed class PasswordResetMailRequestValidator : AbstractValidator<PasswordResetMailRequestDto>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PasswordResetMailRequestValidator"/> class.
    /// </summary>
    public PasswordResetMailRequestValidator()
    {
        RuleFor(request => request.Email)
            .NotEmpty()
            .MaximumLength(Email.MAX_LENGTH)
            .Must(IsAddress).WithMessage("Email is not a valid email address.");
    }

    private static bool IsAddress(string? email)
    {
        try
        {
            Email.Parse(email);
            return true;
        }
        catch (InvalidEmailException)
        {
            return false;
        }
    }
}
