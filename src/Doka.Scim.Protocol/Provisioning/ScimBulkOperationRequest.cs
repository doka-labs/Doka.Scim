namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     The transport-free input of one Bulk request: the suppliers that the request calls at the point where it
///     needs their values.
/// </summary>
/// <remarks>
///     WHY: The selection, the body, the admission coordinator and the transport check are read through suppliers
///     because reading them can fail or reach host code, and they must keep their place after the checks before them.
/// </remarks>
internal sealed class ScimBulkOperationRequest
{
    /// <summary>Gets whether the request uses the method POST, compared as received.</summary>
    internal required bool IsPost { get; init; }

    /// <summary>Gets the coordinator that admits the work of the request; called once, after the body.</summary>
    internal required Func<IScimAdmissionCoordinator> Admission { get; init; }

    /// <summary>Gets the decoding limits of the request.</summary>
    internal required Func<ScimOperationContext, ScimBodyLimits> BodyLimits { get; init; }

    /// <summary>Reads the attribute selection against the schemas of the served catalog; called once.</summary>
    internal required Func<ScimSchemaRegistry?, (string[]? Include, string[]? Exclude)> ReadSelection { get; init; }

    /// <summary>Reads the request body up to the given number of bytes; called once, after the selection.</summary>
    internal required Func<int, CancellationToken, Task<ReadOnlyMemory<byte>>> ReadBodyAsync { get; init; }

    /// <summary>Gets whether the transport has already started the response.</summary>
    internal required Func<bool> ResponseStarted { get; init; }

    /// <summary>Gets whether the transport qualifies for native credentials; called only when needed.</summary>
    internal required Func<CancellationToken, Task<bool>> TransportQualifiedAsync { get; init; }

    /// <summary>
    ///     Gets what the acceptance of the planned request for asynchronous execution needs from the channel; null
    ///     when the channel has no asynchronous execution.
    /// </summary>
    internal ScimAsyncChannel? Async { get; init; }
}
