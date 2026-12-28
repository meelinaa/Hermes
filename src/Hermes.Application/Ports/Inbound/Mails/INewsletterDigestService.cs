namespace Hermes.Application.Ports.Inbound.Mails;

/// <summary>
/// Inbound port that searches for articles and sends one newsletter.
/// </summary>
public interface INewsletterDigestService
{
    Task<Result<bool>> SendAsync(UserId userId, NewsletterId newsId, DateTime digestSlotStartUtc, CancellationToken cancellationToken = default);
}
