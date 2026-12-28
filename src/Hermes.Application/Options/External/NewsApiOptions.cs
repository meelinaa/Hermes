namespace Hermes.Application.Options.External;

/// <summary>
/// Settings for the news API (NewsAPI.org).
/// </summary>
public sealed class NewsApiOptions : IValidatableObject
{
    /// <summary>
    /// Name of the configuration section.
    /// </summary>
    public const string SECTION_NAME = "NewsApi";

    /// <summary>
    /// Former name of the section. It still works, so existing setups keep their API key.
    /// </summary>
    public const string FORMER_SECTION_NAME = "NewsDataIo";

    /// <summary>
    /// The API key used to authenticate against the news provider. Not needed in demo mode.
    /// </summary>
    public string? Key { get; set; }

    /// <summary>
    /// Whether live searches and newsletters contain made-up articles instead of real news, e.g. to show Hermes without an
    /// API key. All of these articles are marked. The API and the worker both need this setting.
    /// </summary>
    public bool DemoMode { get; set; }

    /// <summary>
    /// Maximum number of requests to the news API per day (UTC). The API and the worker share one counter, so both need the
    /// same value.
    /// </summary>
    [Range(1, 100000)]
    public int MaxDailyRequests { get; set; } = 100;

    /// <summary>
    /// How many of these requests the live searches of all users may use. The rest is reserved for newsletters.
    /// 0 turns off live searches.
    /// </summary>
    [Range(0, 100000)]
    public int MaxDailyPreviewRequests { get; set; } = 30;

    /// <summary>
    /// How many requests the live searches of one user may use per day.
    /// </summary>
    [Range(0, 100000)]
    public int MaxDailyPreviewRequestsPerUser { get; set; } = 10;

    /// <summary>
    /// How long the result of a live search is reused when the same search is repeated. This does not use another request.
    /// 0 turns this off.
    /// </summary>
    [Range(0, 1440)]
    public int PreviewCacheMinutes { get; set; } = 10;

    /// <summary>
    /// How long the latest news are reused. The live feed shows them to every user who opens it, so they are the same for all
    /// users and are kept longer than other results. 0 turns this off.
    /// </summary>
    [Range(0, 1440)]
    public int LatestNewsCacheMinutes { get; set; } = 60;

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!DemoMode && string.IsNullOrWhiteSpace(Key))
            yield return new ValidationResult("NewsApi:Key is required unless NewsApi:DemoMode is on.", [nameof(Key)]);
    }
}
