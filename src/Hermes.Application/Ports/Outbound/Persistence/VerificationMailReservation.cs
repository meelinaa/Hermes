namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outcome of <see cref="IUserVerificationStore.TryReserveVerificationMailAsync"/>.
/// </summary>
/// <param name="Status">Whether the mail may be sent.</param>
/// <param name="MailId">The recorded mail; only set for <see cref="VerificationMailReservationStatus.Reserved"/>.</param>
/// <param name="RetryAfter">How long to wait; only set for <see cref="VerificationMailReservationStatus.LimitReached"/>.</param>
public sealed record VerificationMailReservation(VerificationMailReservationStatus Status, long? MailId, TimeSpan? RetryAfter)
{
    /// <summary>Creates the outcome for a mail that may be sent.</summary>
    public static VerificationMailReservation Reserved(long mailId) => new(VerificationMailReservationStatus.Reserved, mailId, null);

    /// <summary>Creates the outcome for a user who is gone or no longer has the address.</summary>
    public static VerificationMailReservation AddressChanged() => new(VerificationMailReservationStatus.AddressChanged, null, null);

    /// <summary>Creates the outcome for too many recent mails.</summary>
    public static VerificationMailReservation LimitReached(TimeSpan retryAfter) => new(VerificationMailReservationStatus.LimitReached, null, retryAfter);
}
