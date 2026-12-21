namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Identity and profile fields from a committed resource revision.</summary>
[PublicAPI]
public sealed record ScimStoredResource(
    string Id,
    string ResourceType,
    string? UserName,
    string? ExternalId,
    string? DisplayName,
    bool? Active,
    DateTimeOffset Created,
    DateTimeOffset LastModified,
    long Revision
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimStoredResource);
}
