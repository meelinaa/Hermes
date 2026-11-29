using System.ComponentModel.DataAnnotations;

namespace Hermes.Application.Options.External;

/// <summary>
/// Configuration options for external NewsData.io &amp; NewsAPI HTTP API integrations.
/// </summary>
public sealed class NewsDataIoOptions
{
    /// <summary>
    /// Configuration section name in appsettings.
    /// </summary>
    public const string SECTION_NAME = "NewsDataIo";

    /// <summary>
    /// The API key used to authenticate against the news provider.
    /// </summary>
    [Required]
    public string Key { get; set; } = null!;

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
}
