using Hermes.Domain.Enums;

namespace Hermes.Application.DTOs.NewsletterSubscription;

/// <summary>
/// One planned delivery of a newsletter and what became of it.
/// </summary>
/// <param name="ScheduledAtUtc">The planned time in UTC.</param>
/// <param name="SentAtUtc">When the mail was sent, in UTC, or <see langword="null"/>.</param>
/// <param name="Status">
/// <see cref="NotificationStatus.Sent"/>, <see cref="NotificationStatus.Skipped"/> (nothing to send, e.g. no matching
/// articles, a paused newsletter, or an address that is not verified), <see cref="NotificationStatus.Failed"/>, or
/// <see cref="NotificationStatus.Pending"/> (running or waiting for another attempt).
/// </param>
/// <param name="FailedAttempts">How many attempts failed.</param>
public sealed record NewsletterDeliveryResponseDto(
    DateTime ScheduledAtUtc,
    DateTime? SentAtUtc,
    NotificationStatus Status,
    int FailedAttempts);
