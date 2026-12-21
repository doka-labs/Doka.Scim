namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     What the SCIM operations behind a channel without SCIM requests need from the host that runs the channel.
/// </summary>
/// <param name="CreateContext">Creates the context of one SCIM operation for the given method.</param>
/// <param name="Admission">Gets the coordinator that admits the work of the SCIM operations.</param>
/// <param name="BodyLimits">Gets the decoding limits of the SCIM operations.</param>
/// <param name="MaximumRequestTargetBytes">Gets the request target limit, which bounds a key search.</param>
/// <param name="ResponseStarted">Gets whether the transport has already started its response.</param>
internal sealed record ScimChannelCalls(
    Func<string, ScimOperationContext> CreateContext,
    Func<IScimAdmissionCoordinator> Admission,
    Func<ScimOperationContext, ScimBodyLimits> BodyLimits,
    int MaximumRequestTargetBytes,
    Func<bool> ResponseStarted
)
{
    /// <summary>Gets the limiter of the search rate; null charges the budgets directly.</summary>
    internal Func<IScimSearchRateLimiter>? RateLimiter { get; init; }

    /// <summary>Creates the logger for events of the given type; null logs under the category of that type.</summary>
    internal Func<Type, ILogger>? Logger { get; init; }

    /// <summary>Gets whether the key ring revoked the key with the given id, or null when it cannot tell.</summary>
    internal Func<Guid, bool>? IsKeyRevoked { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimChannelCalls);
}
