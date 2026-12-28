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
