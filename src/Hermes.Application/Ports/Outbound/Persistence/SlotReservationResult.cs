namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Encapsulates the result and active <see cref="NotificationLog"/> of an atomic slot reservation attempt.
/// </summary>
/// <param name="Status">The status outcome of the reservation.</param>
/// <param name="Log">The associated notification log entity (if acquired).</param>
public sealed record SlotReservationResult(SlotReservationStatus Status, NotificationLog? Log)
{
    /// <summary>
    /// Gets a value indicating whether the worker successfully acquired or reclaimed the execution lease.
    /// </summary>
    [MemberNotNullWhen(true, nameof(Log))]
    public bool IsAcquired => Log is not null;

    /// <summary>Factory method creating a new reservation outcome.</summary>
    public static SlotReservationResult NewReservation(NotificationLog log) => new(SlotReservationStatus.Reserved, log);

    /// <summary>Factory method creating a reclaimed lease outcome.</summary>
    public static SlotReservationResult Reclaimed(NotificationLog log) => new(SlotReservationStatus.Reclaimed, log);

    /// <summary>Factory method creating an already sent outcome.</summary>
    public static SlotReservationResult AlreadySent() => new(SlotReservationStatus.AlreadySent, null);

    /// <summary>Creates a result for a slot that was already completed without sending anything.</summary>
    public static SlotReservationResult AlreadySkipped() => new(SlotReservationStatus.AlreadySkipped, null);

    /// <summary>Factory method creating an active lease in-progress outcome.</summary>
    public static SlotReservationResult ActiveLease() => new(SlotReservationStatus.ActiveLeaseInProgress, null);

    /// <summary>Creates a result indicating that the failed delivery has no attempts left.</summary>
    public static SlotReservationResult RetryLimitReached() => new(SlotReservationStatus.RetryLimitReached, null);
}
