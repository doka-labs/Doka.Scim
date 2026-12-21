namespace Doka.Scim.Protocol.Async;

/// <summary>Protected completion and data-minimized metadata committed together.</summary>
[PublicAPI]
public sealed record ScimAsyncTerminal(
    byte[] ProtectedResult,
    int Status,
    long? ResourceRevision,
    string? ReasonCode,
    ScimPreparedPublication? Publication = null
)
{
    /// <summary>
    ///     Original collection identity established by the trusted completion authority for this operation.
    /// </summary>
    public required string CollectionKey { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAsyncTerminal);
}
