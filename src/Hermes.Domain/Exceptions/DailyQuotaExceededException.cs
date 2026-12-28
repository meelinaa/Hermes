namespace Hermes.Domain.Exceptions;

/// <summary>
/// The daily limit of the news API has been reached. This is not a temporary error, so the job is not repeated.
/// </summary>
public sealed class DailyQuotaExceededException(string message) : Exception(message);
