namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Describes whether a verification mail may be sent.
/// </summary>
public enum VerificationMailReservationStatus
{
    /// <summary>The code is stored, and the mail may be sent.</summary>
    Reserved,

    /// <summary>The user is gone or no longer has this address.</summary>
    AddressChanged,

    /// <summary>Too many mails were sent recently for this user or to this address.</summary>
    LimitReached
}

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
