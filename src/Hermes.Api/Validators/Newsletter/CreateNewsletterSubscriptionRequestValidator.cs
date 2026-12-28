namespace Hermes.Api.Validators.Newsletter;

/// <summary>
/// Validator for <see cref="CreateNewsletterSubscriptionRequestDto"/> to ensure newsletter creation parameters are semantically valid and secure.
/// </summary>
public sealed class CreateNewsletterSubscriptionRequestValidator : AbstractValidator<CreateNewsletterSubscriptionRequestDto>
{
    /// <summary>
    /// Initializes validation rules for delivery schedule, search keywords, categories, languages, and country filters.
    /// Ensures that delivery days and times are specified and within valid domain bounds.
    /// </summary>
    public CreateNewsletterSubscriptionRequestValidator()
    {
        RuleFor(request => request.SendOnWeekdays)
            .NotEmpty().WithMessage("At least one weekday must be specified for digest delivery.")
            .MustBeKnown();

        RuleFor(request => request.SendAtTimes)
            .NotEmpty().WithMessage("At least one delivery time must be specified for digest delivery.")
            .Must(times => times is null || times.Count <= NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES)
            .WithMessage($"At most {NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES} delivery times may be specified.");

        RuleFor(request => request.Keywords).MustBeKeywords();
        RuleFor(request => request.Category).MustBeKnown();
        RuleFor(request => request.Languages).MustBeKnown();
        RuleFor(request => request.Countries).MustBeKnown();
    }
}
