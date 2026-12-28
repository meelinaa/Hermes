namespace Hermes.Application.EventHandlers;

/// <summary>
/// Sends a verification mail to the new address after a user has changed it.
/// </summary>
public sealed class UserEmailChangedEventHandler(
    IVerificationMailJobService verificationMailJobService,
    ILogger<UserEmailChangedEventHandler> logger)
    : IDomainEventHandler<UserEmailChangedEvent>
{
    public Task HandleAsync(UserEmailChangedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        logger.LogInformation("Handling UserEmailChangedEvent for user {UserId}. Enqueueing new verification email.", domainEvent.UserId.Value);
        verificationMailJobService.EnqueueSendVerificationMail(domainEvent.UserId);
        return Task.CompletedTask;
    }
}
