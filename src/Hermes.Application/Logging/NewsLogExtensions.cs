using Microsoft.Extensions.Logging;

namespace Hermes.Application.Logging;

/// <summary>
/// Source-generated logger methods for live news searches.
/// </summary>
public static partial class NewsLogExtensions
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "A live search failed because the news API could not be reached or returned an error.")]
    public static partial void LogNewsSearchFailed(this ILogger logger, Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Live searches do not work because NewsDataIo:Key is missing. Set the key or turn on NewsDataIo:DemoMode.")]
    public static partial void LogNewsApiKeyMissing(this ILogger logger);
}
