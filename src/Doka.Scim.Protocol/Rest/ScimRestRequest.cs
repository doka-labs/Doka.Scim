namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     The transport-free input of one REST request: the addressed record, the channel and the suppliers the
///     SCIM operations behind it need.
/// </summary>
internal sealed class ScimRestRequest
{
    /// <summary>Gets the channel that serves the request.</summary>
    internal required ScimRestChannelOptions Channel { get; init; }

    /// <summary>Gets the addressed collection.</summary>
    internal required ScimRestResource Resource { get; init; }

    /// <summary>Gets the addressed key, as decoded from the route; empty for a request to the collection.</summary>
    internal required string Key { get; init; }

    /// <summary>
    ///     Gets the decoded query parameters of a request to the collection, by exact name, or null for a request to a
    ///     record.
    /// </summary>
    internal IReadOnlyList<KeyValuePair<string, string>>? Query { get; init; }

    /// <summary>
    ///     Measures the request target of a list request against the given limit and returns the bytes a cursor may
    ///     take, given the largest cursor the grants allow; null allows the largest cursor.
    /// </summary>
    internal Func<int, int, int>? ReadCursorBudget { get; init; }

    /// <summary>Gets the method token as received; compare it ordinally with <see cref="ScimHttpMethods" />.</summary>
    internal required string Method { get; init; }

    /// <summary>Gets the request conditions, which the channel evaluates against the customer record.</summary>
    internal ScimConditionFields Conditions { get; init; } = ScimConditionFields.None;

    /// <summary>Gets the raw values of the Idempotency-Key field, or null when the request has none.</summary>
    internal required IReadOnlyList<string>? IdempotencyKey { get; init; }

    /// <summary>
    ///     Checks the media type and the declared length of the body from the header fields alone; called after the
    ///     authorization and before the request conditions.
    /// </summary>
    internal required Action CheckContent { get; init; }

    /// <summary>Reads the customer body; called once, after the request conditions held.</summary>
    internal required Func<CancellationToken, Task<ReadOnlyMemory<byte>>> ReadBodyAsync { get; init; }

    /// <summary>Creates the context of one SCIM operation that runs for the request.</summary>
    internal required Func<string, ScimOperationContext> CreateContext { get; init; }

    /// <summary>Gets the coordinator that admits the work of the SCIM operations.</summary>
    internal required Func<IScimAdmissionCoordinator> Admission { get; init; }

    /// <summary>Gets the decoding limits of the SCIM operations.</summary>
    internal required Func<ScimOperationContext, ScimBodyLimits> BodyLimits { get; init; }

    /// <summary>Gets the request target limit of the host, which bounds the key search.</summary>
    internal required int MaximumRequestTargetBytes { get; init; }

    /// <summary>Gets whether the transport has already started the response.</summary>
    internal required Func<bool> ResponseStarted { get; init; }

    /// <summary>Gets the limiter of the search rate; null charges the budgets directly.</summary>
    internal Func<IScimSearchRateLimiter>? RateLimiter { get; init; }

    /// <summary>Creates the logger for events of the given type; null logs under the category of that type.</summary>
    internal Func<Type, ILogger>? Logger { get; init; }

    /// <summary>Gets whether the key ring revoked the key with the given id, or null when it cannot tell.</summary>
    internal Func<Guid, bool>? IsKeyRevoked { get; init; }

    /// <summary>Creates the context of one SCIM operation of the request, which runs as REST input.</summary>
    internal ScimOperationContext Context(
        string method
    )
    {
        var context = CreateContext(method);
        context.Input = ScimChannelKind.Rest;

        return context;
    }

    /// <summary>Gets what the SCIM operations behind the request need from the host.</summary>
    internal ScimChannelCalls Calls()
        => new(Context, Admission, BodyLimits, MaximumRequestTargetBytes, ResponseStarted)
        {
            RateLimiter = RateLimiter,
            Logger = Logger,
            IsKeyRevoked = IsKeyRevoked,
        };
}
