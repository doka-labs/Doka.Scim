namespace Doka.Scim.Protocol.Async;

/// <summary>Trusted feed keys and the revision of the object, credential and field disclosure policy.</summary>
/// <remarks>Change the disclosure revision when the effective operation grants change, including subject identifiers
/// and relationship visibility. When a completion feed has no separate disclosure revision, this revision must
/// also track changes to the feed's effective disclosure policy.</remarks>
[PublicAPI]
public sealed record ScimAsyncGrant(
    ScimProvisioningScope Scope,
    ScimResourceTypeDefinition ResourceType,
    string DisclosureRevision,
    string Issuer,
    string Audience,
    SigningCredentials SigningCredentials,
    ScimSetEncryption? Encryption = null,
    ScimSetFeed? CompletionFeed = null
)
{
    /// <summary>Optional explicit authorization for native returnable device credentials in this completion.</summary>
    public ScimCompletionCredentials? Credentials { get; init; }

    /// <summary>Per-recipient authorization for additional identifiers on completion SETs.</summary>
    public ScimSetEventPolicy? SubjectPolicy { get; init; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimAsyncGrant);
}
