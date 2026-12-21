namespace Doka.Scim.Protocol.Search;

/// <summary>
///     The transport-free input of one search: the addressed collection, the values read from the request and the
///     suppliers that the search calls at the point where it needs their values.
/// </summary>
/// <remarks>
///     WHY: The request target, the body, the query and the attribute selection are read through suppliers because
///     reading them can fail, and those failures must keep their place after the authorization and inside the
///     charge of a malformed request.
/// </remarks>
internal sealed class ScimSearchOperationRequest
{
    /// <summary>Gets the endpoint of the searched collection, or the empty string for a search at the root.</summary>
    internal required string Path { get; init; }

    /// <summary>Gets the resource types the search addresses.</summary>
    internal required ScimResourceTypeDefinition[] Types { get; init; }

    /// <summary>Gets the largest body a POST search may send.</summary>
    internal required int MaximumBodyBytes { get; init; }

    /// <summary>Gets whether the search is a POST SearchRequest, compared as received.</summary>
    internal required bool IsPost { get; init; }

    /// <summary>Gets the negotiated response media type.</summary>
    internal required string MediaType { get; init; }

    /// <summary>Gets the request target limit of the host, before the grants lower it.</summary>
    internal required int MaximumRequestTargetBytes { get; init; }

    /// <summary>Gets the number of filter parameters in the request target, or null when it has none.</summary>
    internal required int? UriFilters { get; init; }

    /// <summary>Gets the raw field lines of the request conditions.</summary>
    internal required ScimConditionFields Conditions { get; init; }

    /// <summary>
    ///     Measures the request target against the given limit and returns the bytes a cursor may take, given the
    ///     largest cursor the grants allow; called once, first among the reads.
    /// </summary>
    internal required Func<int, int, int> ReadCursorBudget { get; init; }

    /// <summary>
    ///     Reads the body of a POST search up to the given number of bytes; called once, after the target.
    /// </summary>
    internal required Func<int, CancellationToken, Task<ReadOnlyMemory<byte>>> ReadBodyAsync { get; init; }

    /// <summary>Gets the decoded query parameters; called once, after the body.</summary>
    internal required Func<IEnumerable<KeyValuePair<string, string>>> ReadQuery { get; init; }

    /// <summary>Splits the values of an attribute selection parameter of the query; called while parsing.</summary>
    internal required Func<string, string[], string[]> ReadProjection { get; init; }

    /// <summary>Gets the decoding limits of the search.</summary>
    internal required Func<ScimOperationContext, ScimBodyLimits> BodyLimits { get; init; }

    /// <summary>Gets the coordinator that admits the work of the search; called once, after the rate charge.</summary>
    internal required Func<IScimAdmissionCoordinator> Admission { get; init; }

    /// <summary>Gets whether the transport has already started the response.</summary>
    internal required Func<bool> ResponseStarted { get; init; }

    /// <summary>Gets whether the key ring revoked the key with the given id, or null when it cannot tell.</summary>
    internal Func<Guid, bool>? IsKeyRevoked { get; init; }

    /// <summary>
    ///     Gets the limiter of the search rate; called once per charge. Null charges the budgets directly.
    /// </summary>
    internal Func<IScimSearchRateLimiter>? RateLimiter { get; init; }

    /// <summary>
    ///     Creates the logger for events of the given type; called only when an event is logged. Null logs under
    ///     the category of that type.
    /// </summary>
    internal Func<Type, ILogger>? Logger { get; init; }

    /// <summary>Creates the logger for events of the given type.</summary>
    internal ILogger LoggerFor(
        ScimOperationContext context,
        Type type
    ) => Logger?.Invoke(type)
        ?? context
            .Services
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger(type);
}
