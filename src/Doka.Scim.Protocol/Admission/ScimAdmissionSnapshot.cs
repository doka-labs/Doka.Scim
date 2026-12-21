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
    /// <summary>All occupied permits, whatever their use.</summary>
    public int Active => Requests + Workers + SerialReservations;
}
