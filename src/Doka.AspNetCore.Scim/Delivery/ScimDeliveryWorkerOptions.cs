namespace Doka.AspNetCore.Scim.Delivery;

/// <summary>Configuration for the hosted worker that dispatches the registered delivery targets.</summary>
/// <remarks>
///     Register an instance before or after <c>AddScimProvider</c> or <c>AddScimDeliveryWorker</c>; the last
///     registration applies.
/// </remarks>
[PublicAPI]
public sealed class ScimDeliveryWorkerOptions
{
    /// <summary>
    ///     Dispatches the delivery targets in this process. Set to false when another process dispatches them; writes
    ///     still record their deliveries for that process.
    /// </summary>
    public bool Enabled { get; init; } = true;
}
