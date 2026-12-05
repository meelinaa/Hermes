namespace Hermes.Api.Validators.Newsletter;

/// <summary>
/// Validator for the UpdateNewsletterSubscriptionRequestDto DTO to ensure update parameters are valid.
/// </summary>
public sealed class UpdateNewsletterSubscriptionRequestValidator : AbstractValidator<UpdateNewsletterSubscriptionRequestDto>
{
    /// <summary>
    /// Initializes validation rules for newsletter subscription updates.
    /// </summary>
    public UpdateNewsletterSubscriptionRequestValidator()
    {
        RuleFor(request => request.Id)
            .GreaterThan(0).WithMessage("Subscription ID must be greater than zero.");

        RuleFor(request => request.SendOnWeekdays).MustBeKnown();

        RuleFor(request => request.SendAtTimes)
            .Must(times => times is null || times.Count <= NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES)
            .WithMessage($"At most {NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES} delivery times may be specified.");

        RuleFor(request => request.Keywords).MustBeKeywords();
        RuleFor(request => request.Category).MustBeKnown();
        RuleFor(request => request.Languages).MustBeKnown();
        RuleFor(request => request.Countries).MustBeKnown();
    }
}
