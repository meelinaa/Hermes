namespace Hermes.Application.Errors.Newsletter;

/// <summary>
/// Error representing an attempt to create more newsletter subscriptions than allowed per user.
/// Maps to HTTP 409 Conflict with custom Problem Type (https://hermes.dev/problems/subscription-limit-reached).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="SubscriptionLimitReachedError"/> class.
/// </remarks>
/// <param name="maxSubscriptions">The maximum number of subscriptions per user.</param>
public sealed class SubscriptionLimitReachedError(int maxSubscriptions) : DomainError($"You can have at most {maxSubscriptions} newsletter subscriptions. Delete one to create a new one.")
{
}
