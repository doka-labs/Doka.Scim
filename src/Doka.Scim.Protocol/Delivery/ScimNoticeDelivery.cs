namespace Doka.Scim.Protocol.Delivery;

/// <summary>An operator notice together with the state of its own delivery.</summary>
/// <param name="Notice">The notice as the incident sink receives it.</param>
/// <param name="Attempts">Started deliveries of this notice, including refused ones.</param>
/// <param name="Accepted">Time the sink or an administrator accepted the notice, or null while it is open.</param>
/// <param name="NextAttempt">Earliest next delivery of an open notice, or null after its acceptance.</param>
[PublicAPI]
public sealed record ScimNoticeDelivery(
    ScimIncidentNotice Notice,
    int Attempts,
    DateTimeOffset? Accepted,
    DateTimeOffset? NextAttempt
);
