using FluentValidation;
using Hermes.Application.DTOs.User;
using Hermes.Domain.ValueObjects;

namespace Hermes.Api.Validators.Users;

/// <summary>
/// Validator for the UserProfileUpdateRequestDto DTO to ensure update parameters are valid.
/// </summary>
public sealed class UserProfileUpdateRequestValidator : AbstractValidator<UserProfileUpdateRequestDto>
{
    /// <summary>
    /// Initializes validation rules for profile update requirements including conditional checks for password updates.
    /// </summary>
    public UserProfileUpdateRequestValidator()
    {
        RuleFor(request => request.Id)
            .GreaterThan(0).WithMessage("User Id is required for update.");

        RuleFor(request => request.Name)
            .NotEmpty().WithMessage("Name is required.")
            .MaximumLength(100).WithMessage("Name cannot exceed 100 characters.");

        RuleFor(request => request.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("A valid email address is required.")
            .MaximumLength(Email.MAX_LENGTH).WithMessage($"Email cannot exceed {Email.MAX_LENGTH} characters.");

        // Without a new password, the current one stays the same.
        When(request => !string.IsNullOrEmpty(request.NewPassword), () =>
        {
            RuleFor(request => request.CurrentPassword)
                .NotEmpty().WithMessage("Current password is required when setting a new password.");
            RuleFor(request => request.NewPassword).MustBeValidNewPassword("New password");
        });
    }
}
