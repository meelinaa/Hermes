using FluentResults;
using Hermes.Application.Errors;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Inbound port for unsubscribing through the signed link in a newsletter mail. No login is required: the link itself is the proof.
/// </summary>
public interface INewsletterUnsubscribeService
{
    /// <summary>
    /// Checks a link without changing anything. Used when the link is opened, because mail scanners and link previews
    /// open links automatically and must not unsubscribe anyone.
    /// </summary>
    /// <param name="token">The token from the link.</param>
    /// <returns>The newsletter subscription the link belongs to, or an <see cref="InvalidUnsubscribeTokenError"/>.</returns>
    Result<NewsletterId> CheckToken(string? token);

    /// <summary>
    /// Pauses the newsletter subscription the link belongs to. The configuration is kept, so the user can activate it again.
    /// Also succeeds if the subscription is already paused or deleted: in every case no further mails are sent.
    /// </summary>
    /// <param name="token">The token from the link.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The newsletter subscription the link belongs to, or an <see cref="InvalidUnsubscribeTokenError"/>.</returns>
    ValueTask<Result<NewsletterId>> UnsubscribeAsync(string? token, CancellationToken cancellationToken = default);
}
