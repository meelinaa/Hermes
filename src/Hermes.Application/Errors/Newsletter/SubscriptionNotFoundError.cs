namespace Hermes.Application.Errors.Newsletter;

/// <summary>
/// Error representing a newsletter subscription that does not exist or belongs to another user. Both look the same, so users
/// cannot find out which subscriptions exist. Maps to HTTP 404 Not Found.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="SubscriptionNotFoundError"/> class.
/// </remarks>
public sealed class SubscriptionNotFoundError() : DomainError("Newsletter subscription not found.")
{
}
