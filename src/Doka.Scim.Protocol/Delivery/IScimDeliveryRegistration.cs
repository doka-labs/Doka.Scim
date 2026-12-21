namespace Doka.Scim.Protocol.Delivery;

/// <summary>Resolves one recipient dispatcher in a fresh host scope for each work cycle.</summary>
[PublicAPI]
public interface IScimDeliveryRegistration
{
    /// <summary>Resolves scoped store and recipient dependencies for one independently retryable target.</summary>
    IScimDeliveryDispatcher Resolve(
        IServiceProvider services
    );
}
