namespace Hermes.Application.Ports.Inbound.Mails;

/// <summary>
/// Inbound port that sends a mail with a verification code.
/// </summary>
public interface IVerificationDigestService
{
    Task<Result<bool>> SendAsync(UserId userId, CancellationToken cancellationToken = default);
}
