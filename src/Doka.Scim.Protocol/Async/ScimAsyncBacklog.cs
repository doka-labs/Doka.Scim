namespace Doka.Scim.Protocol.Async;

/// <summary>Counts durably accepted operations without a terminal state, for operational diagnosis.</summary>
/// <remarks>
///     The counts cover every tenant and source of the store and carry no request data. A claim only marks that a
///     worker picked the operation; it neither reserves the operation nor delays its recovery.
/// </remarks>
/// <param name="Waiting">Operations no worker holds: never claimed, or the last attempt ended without a result.</param>
/// <param name="Active">Operations claimed at or after the instant the caller supplied.</param>
/// <param name="Stale">
///     Operations claimed before that instant: their worker stopped without ending the attempt. The next scan of
///     any worker picks them up like waiting operations.
/// </param>
[PublicAPI]
public sealed record ScimAsyncBacklog(
    int Waiting,
    int Active,
    int Stale
);
