namespace Doka.Scim.Protocol.Delivery;

/// <summary>
///     Completed messages of one registered application delivery pipeline whose retention ended and that the cleanup
///     has not handled yet.
/// </summary>
/// <param name="Payloads">Messages whose released values are due for removal.</param>
/// <param name="Records">Messages without values whose remaining record is due for removal.</param>
[PublicAPI]
public sealed record ScimDeliveryCleanupBacklog(
    long Payloads,
    long Records
);
