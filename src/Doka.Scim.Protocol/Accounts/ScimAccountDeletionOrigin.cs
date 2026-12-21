namespace Doka.Scim.Protocol.Accounts;

/// <summary>Identifies the deleted SCIM user within the projection's trusted tenant.</summary>
[PublicAPI]
public sealed record ScimAccountDeletionOrigin(
    string SourceId,
    string UserId
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountDeletionOrigin);
}
