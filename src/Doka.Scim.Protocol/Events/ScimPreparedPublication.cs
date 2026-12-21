namespace Doka.Scim.Protocol.Events;

/// <summary>
///     A feed-specific original or a metadata-only obligation when a required full representation could not be
///     proven.
/// </summary>
[PublicAPI]
public sealed record ScimPreparedPublication(
    ScimSetFeed Feed,
    string? Jti,
    byte[]? ProtectedToken,
    string? Digest,
    string? BlockReason,
    IReadOnlyList<string> NoticePaths,
    string Agreement,
    int? CompactLength = null
)
{
    /// <summary>Declares recipient-specific ordering prerequisites for outgoing publication.</summary>
    public ScimPushPrerequisites Prerequisites { get; init; } = new();

    /// <summary>Identifies the resource whose creation this specific provisioning SET announces.</summary>
    public string? CreatedResource { get; init; }

    /// <summary>
    ///     Stable confirmed effect revision and applied status in the agreement's application/link scope.
    /// </summary>
    public KeyValuePair<string, bool>? LifecycleEffect { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimPreparedPublication);
}
