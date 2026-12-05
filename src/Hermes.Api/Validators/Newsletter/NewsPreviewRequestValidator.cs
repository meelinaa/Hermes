namespace Hermes.Api.Validators.Newsletter;

/// <summary>
/// Validator for <see cref="NewsPreviewRequestDto"/> ensuring live feed preview filter queries conform to bounds.
/// </summary>
public sealed class NewsPreviewRequestValidator : AbstractValidator<NewsPreviewRequestDto>
{
    /// <summary>
    /// Initializes validation rules for keywords length and valid enumeration values for categories, languages, and countries.
    /// Protects downstream external providers from excessive query strings.
    /// </summary>
    public NewsPreviewRequestValidator()
    {
        RuleFor(request => request.Keywords)
            .MaximumLength(NewsletterSubscriptionLimitConstants.MAX_SEARCH_LENGTH)
            .WithMessage($"Keywords query cannot exceed {NewsletterSubscriptionLimitConstants.MAX_SEARCH_LENGTH} characters.");

        RuleFor(request => request.Categories).MustBeKnown();
        RuleFor(request => request.Languages).MustBeKnown();
        RuleFor(request => request.Countries).MustBeKnown();
    }
}
