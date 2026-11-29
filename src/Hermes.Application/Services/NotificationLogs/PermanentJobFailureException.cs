namespace Hermes.Application.Services.NotificationLogs;

/// <summary>
/// A background job failed for a reason that a retry cannot fix, e.g. because the daily limit of the news API is reached.
/// The worker marks such jobs as failed but does not repeat them.
/// </summary>
/// <param name="message">The reason.</param>
public sealed class PermanentJobFailureException(string message) : Exception(message);
