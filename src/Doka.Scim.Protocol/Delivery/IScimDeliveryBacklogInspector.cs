namespace Doka.Scim.Protocol.Delivery;

/// <summary>Reads aggregate backlog measurements for one trusted delivery registration.</summary>
[PublicAPI]
public interface IScimDeliveryBacklogInspector
{
    /// <summary>Reads open delivery counts, age and attempts without exposing individual target operations.</summary>
    Task<ScimDeliveryBacklog> ReadBacklogAsync(
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Counts completed messages whose retention ended and that the cleanup has not handled yet. A count that keeps
    ///     growing points to a failing cleanup.
    /// </summary>
    Task<ScimDeliveryCleanupBacklog> ReadCleanupBacklogAsync(
        CancellationToken cancellationToken
    );
}
