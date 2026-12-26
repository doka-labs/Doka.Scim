namespace Doka.Scim.Protocol.Async;

/// <summary>
///     The transport-free input of one retrieval of an asynchronous result: the addressed result, the method as
///     received, the conditions and the suppliers that the retrieval calls at the point where it needs their values.
/// </summary>
/// <remarks>
///     WHY: The admission coordinator and the transport check are read through suppliers because they reach host
///     code, and they must keep their place after the checks before them.
/// </remarks>
internal sealed class ScimAsyncResultRequest
{
    /// <summary>Gets the transaction identifier of the addressed operation or Bulk directory.</summary>
    internal required string Transaction { get; init; }

    /// <summary>Gets the index of the addressed Bulk part as received, or null.</summary>
    internal required string? Index { get; init; }

    /// <summary>Gets the method of the retrieval, compared as received.</summary>
    internal required string Method { get; init; }

    /// <summary>Gets the raw field lines of the request conditions.</summary>
    internal required ScimConditionFields Conditions { get; init; }

    /// <summary>Gets the coordinator that admits the read; called once, after the address checks.</summary>
    internal required Func<IScimAdmissionCoordinator> Admission { get; init; }

    /// <summary>Gets whether the transport qualifies for native credentials; called only when needed.</summary>
    internal required Func<CancellationToken, Task<bool>> TransportQualifiedAsync { get; init; }
}
