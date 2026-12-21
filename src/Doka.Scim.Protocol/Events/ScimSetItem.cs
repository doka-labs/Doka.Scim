namespace Doka.Scim.Protocol.Events;

/// <summary>One protected delivery and its immutable issuer token identifier.</summary>
[PublicAPI]
public sealed record ScimSetItem(
    string Id,
    byte[] ProtectedToken,
    int? CompactLength = null,
    string? SubjectUri = null,
    string? Transaction = null
)
{
    /// <summary>Declares recipient-specific ordering prerequisites for outgoing publication.</summary>
    public ScimPushPrerequisites Prerequisites { get; init; } = new();

    /// <summary>Identifies the resource whose creation this specific provisioning SET announces.</summary>
    public string? CreatedResource { get; init; }

    /// <summary>Marks an outgoing SET that announces the deletion of its subject with a delete event.</summary>
    public bool AnnouncesDeletion { get; init; }

    /// <summary>Marks an outgoing SET that removes its subject from the feed with a feed removal event.</summary>
    public bool RemovesFromFeed { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimSetItem);
}
