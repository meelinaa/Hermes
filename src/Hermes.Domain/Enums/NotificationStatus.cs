namespace Hermes.Domain.Enums;

/// <summary>
/// What happened to a newsletter that was due.
/// </summary>
public enum NotificationStatus
{
    Pending,
    Sent,
    Failed,
    Skipped
}
