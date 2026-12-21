namespace Doka.Scim.Protocol.Search;

/// <summary>Opaque installation-shared actor and audience epochs plus their currently observed host revision.</summary>
[PublicAPI]
public sealed record ScimCursorAuthorizationStamp(
    string Actor,
    string Audience,
    string Revision
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimCursorAuthorizationStamp);
}
