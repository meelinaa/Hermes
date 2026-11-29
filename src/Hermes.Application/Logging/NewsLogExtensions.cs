using Hermes.Application.Ports.Outbound.External;
using Microsoft.Extensions.Logging;

namespace Hermes.Application.Logging;

/// <summary>
/// Source-generated logger methods for live news searches and the articles of newsletters.
/// </summary>
public static partial class NewsLogExtensions
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "A live search failed because the news API could not be reached or returned an error.")]
    public static partial void LogNewsSearchFailed(this ILogger logger, Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Live searches do not work because NewsApi:Key is missing. Set the key or turn on NewsApi:DemoMode.")]
    public static partial void LogNewsApiKeyMissing(this ILogger logger);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Newsletter {NewsId} was skipped because the news API cannot answer its filters ({Support}).")]
    public static partial void LogNewsletterQueryNotSupported(this ILogger logger, int newsId, NewsQuerySupport support);
}
