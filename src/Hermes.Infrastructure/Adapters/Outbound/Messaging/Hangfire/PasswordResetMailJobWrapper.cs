using Hangfire;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Domain.ValueObjects;

namespace Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;

/// <summary>
/// Queues mails with a link for a new password in Hangfire. The job only contains the id of the user.
/// </summary>
public sealed class PasswordResetMailJobWrapper(IBackgroundJobClient backgroundJobClient) : IPasswordResetMailJobService
{
    /// <inheritdoc />
    public string? EnqueueSendPasswordResetMail(UserId? userId)
    {
        if (userId is { Value: <= 0 })
            throw new ArgumentOutOfRangeException(nameof(userId), "User id must be positive.");

        // Without an account, the id is 0 and the job does nothing. Queuing it takes as long as queuing a real one.
        UserId user = userId ?? new UserId(0);
        return backgroundJobClient.Enqueue<NotificationJobService>(notificationJobs =>
            notificationJobs.SendPasswordResetMailAsync(user, CancellationToken.None));
    }
}
