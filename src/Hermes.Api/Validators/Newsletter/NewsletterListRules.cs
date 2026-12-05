namespace Hermes.Api.Validators.Newsletter;

/// <summary>
/// Rules for the lists of newsletters and live searches. Without a limit, a small request could store many megabytes and
/// need a lot of memory (H10). Each list has at most one error. Errors for all values would also need a lot of memory.
/// </summary>
internal static class NewsletterListRules
{
    /// <summary>
    /// Allows all known values, but not more values than that. Otherwise, some of them would be duplicates.
    /// </summary>
    /// <param name="rule">The rule for the list.</param>
    public static IRuleBuilderOptions<T, List<TEnum>?> MustBeKnown<T, TEnum>(this IRuleBuilder<T, List<TEnum>?> rule)
        where TEnum : struct, Enum =>
        rule.Must(values => values is null || (values.Count <= Enum.GetValues<TEnum>().Length && values.All(value => Enum.IsDefined(value))))
            .WithMessage("'{PropertyName}' contains unknown or too many values.");

    /// <summary>
    /// Checks the number and the length of keywords.
    /// </summary>
    /// <param name="rule">The rule for the keywords.</param>
    public static IRuleBuilderOptions<T, List<string>?> MustBeKeywords<T>(this IRuleBuilderInitial<T, List<string>?> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(keywords => keywords is null || keywords.Count <= NewsletterSubscriptionLimitConstants.MAX_KEYWORDS)
            .WithMessage($"At most {NewsletterSubscriptionLimitConstants.MAX_KEYWORDS} keywords may be specified.")
            .Must(keywords => keywords is null || !keywords.Any(string.IsNullOrWhiteSpace))
            .WithMessage("Keywords cannot be empty.")
            .Must(keywords => keywords is null || keywords.All(keyword => keyword.Length <= NewsletterSubscriptionLimitConstants.MAX_KEYWORD_LENGTH))
            .WithMessage($"Individual keywords cannot exceed {NewsletterSubscriptionLimitConstants.MAX_KEYWORD_LENGTH} characters.");
}
