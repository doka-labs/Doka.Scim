namespace Doka.Scim.Protocol.Delivery;

/// <summary>Scoped dispatch contract consumed by the ordinary hosted worker or an application scheduler.</summary>
[PublicAPI]
public interface IScimDeliveryDispatcher
{
    /// <summary>Attempts at most one eligible target message and maintains completed payload retention.</summary>
    Task<ScimDeliveryProgress> DispatchAsync(
        CancellationToken cancellationToken
    );
}
