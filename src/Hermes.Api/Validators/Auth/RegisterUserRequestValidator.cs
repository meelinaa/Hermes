using FluentValidation;
using Hermes.Application.DTOs.User;
using Hermes.Domain.ValueObjects;
using Hermes.Api.Validators.Users;

namespace Hermes.Api.Validators.Auth;

/// <summary>
/// Validator for the RegisterUserRequestDto DTO to ensure user registration inputs are valid.
/// </summary>
public sealed class RegisterUserRequestValidator : AbstractValidator<RegisterUserRequestDto>
{
    /// <summary>
    /// Initializes validation rules for name and password requirements in user registration.
    /// </summary>
    public RegisterUserRequestValidator()
    {
        RuleFor(request => request.Name)
            .NotEmpty().WithMessage("Name is required.")
            .MaximumLength(100).WithMessage("Name cannot exceed 100 characters.");

        RuleFor(request => request.Email)
            .NotEmpty().WithMessage("Email is required.")
            .Must(Email.CanBeUsed).WithMessage("A valid email address is required.")
            .MaximumLength(Email.MAX_LENGTH).WithMessage($"Email cannot exceed {Email.MAX_LENGTH} characters.");

        RuleFor(request => request.Password).MustBeValidNewPassword("Password");

        When(request => request.TimeZone is not null, () => RuleFor(request => request.TimeZone).MustBeTimeZone());
    }
}
