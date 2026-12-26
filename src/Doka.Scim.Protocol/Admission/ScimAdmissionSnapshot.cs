namespace Doka.Scim.Protocol.Admission;

/// <summary>Occupancy of one admission budget at the moment it was read, for operational diagnosis.</summary>
/// <remarks>
///     The counts carry no tenant, source, client or request data. Work that was durably accepted and waits for a
///     worker holds no permit and does not appear here.
/// </remarks>
/// <param name="Capacity">Maximum number of permits the budget grants at once.</param>
/// <param name="Requests">Permits held for <see cref="ScimAdmissionUse.Request" />.</param>
/// <param name="Workers">Permits held for <see cref="ScimAdmissionUse.Worker" />.</param>
/// <param name="SerialReservations">Permits held for <see cref="ScimAdmissionUse.SerialReservation" />.</param>
/// <param name="Waiting">Callers queued for a permit.</param>
[PublicAPI]
public sealed record ScimAdmissionSnapshot(
    int Capacity,
    int Requests,
    int Workers,
    int SerialReservations,
    int Waiting
)
{
    /// <summary>The hosts that draw on the budget.</summary>
    public ScimAdmissionScope Scope { get; init; }

    /// <summary>The wait queue in force, or null when a full budget answers at once.</summary>
    public ScimAdmissionQueuePolicy? Queue { get; init; }

    /// <summary>The time the longest queued caller has waited, or null when nobody waits.</summary>
    public TimeSpan? OldestWait { get; init; }

    /// <summary>
    ///     Occupied permits whose work ended on the reading host but whose return was not recorded. They stay
    ///     occupied until verified recovery.
    /// </summary>
    public int Unreturned { get; init; }

    /// <summary>Occupied permits above the capacity after it was reduced.</summary>
    public int ActiveAboveLimit => Math.Max(0, Active - Capacity);

    /// <summary>Queued callers above the queue limit after it was reduced or waiting was disabled.</summary>
    public int WaitingAboveLimit => Math.Max(0, Waiting - (Queue?.Capacity ?? 0));

    /// <summary>All occupied permits, whatever their use.</summary>
    public int Active => Requests + Workers + SerialReservations;
}
