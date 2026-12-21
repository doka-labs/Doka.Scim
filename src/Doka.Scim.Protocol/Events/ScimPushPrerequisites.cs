namespace Doka.Scim.Protocol.Events;

/// <summary>Trusted host-declared SET receipts and resource creation prerequisites in one feed incarnation.</summary>
[PublicAPI]
public sealed record ScimPushPrerequisites
{
    /// <summary>Exact issuer SET identifiers whose receipt is required.</summary>
    public IReadOnlyCollection<string> Events { get; init; } = [];

    /// <summary>Resource identifiers whose creation must have reached this recipient.</summary>
    public IReadOnlyCollection<string> Resources { get; init; } = [];

    /// <summary>
    ///     Holds the operation for a verified external prerequisite the host could not establish on publication.
    /// </summary>
    public bool RequiresReview { get; init; }
}
