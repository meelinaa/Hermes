namespace Hermes.Api.Validators.Users;

/// <summary>
/// Validates a new time zone (<see cref="UserTimeZoneRequestDto"/>).
/// </summary>
public sealed class UserTimeZoneRequestValidator : AbstractValidator<UserTimeZoneRequestDto>
{
    /// <summary>
    /// Creates the rules.
    /// </summary>
    public UserTimeZoneRequestValidator() =>
        RuleFor(request => request.TimeZone).MustBeTimeZone();
}
