namespace Doka.Scim.Protocol.Delivery;

/// <summary>Sends the pending target messages of the outbox, one per call.</summary>
[PublicAPI]
public interface IScimDeliveryDispatcher
{
    /// <summary>
    ///     Gets the target this dispatcher serves and the message its latest pass worked on, also after that pass
    ///     failed.
    /// </summary>
    ScimDeliverySubject Subject { get; }

    /// <summary>
    ///     Attempts at most one eligible target message and then removes what the configured retention no longer
    ///     covers.
    ///     A failed removal is logged and never stops a delivery.
    /// </summary>
    Task<ScimDeliveryProgress> DispatchAsync(
        CancellationToken cancellationToken
    );
}
