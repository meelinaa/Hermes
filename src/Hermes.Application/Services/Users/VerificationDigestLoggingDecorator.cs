namespace Hermes.Application.Services.Users;

/// <summary>
/// Logs the result of each verification mail, so <see cref="VerificationDigestService"/> only has to send them.
/// </summary>
public sealed class VerificationDigestLoggingDecorator(
    IVerificationDigestService inner,
    ILogger<VerificationDigestLoggingDecorator> logger) : IVerificationDigestService
{
    private readonly IVerificationDigestService _inner = inner;
    private readonly ILogger<VerificationDigestLoggingDecorator> _logger = logger;

    public async Task<Result<bool>> SendAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        try
        {
            Result<bool> result = await _inner.SendAsync(userId, cancellationToken);

            if (result.IsFailed)
            {
                _logger.LogError("Verification digest failed for user {UserId}: {Error}", userId.Value, result.Errors[0].Message);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            _logger.LogVerificationCanceled(userId.Value);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogVerificationFailed(ex, userId.Value);
            throw;
        }
    }
}
