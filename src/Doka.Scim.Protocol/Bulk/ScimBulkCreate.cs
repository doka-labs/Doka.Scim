namespace Doka.Scim.Protocol.Bulk;

/// <summary>A validated and authorized resource create with its provider-reserved identity.</summary>
[PublicAPI]
public sealed record ScimBulkCreate(
    string ReservedId,
    ScimProvisioningScope Scope,
    ScimResourceTypeDefinition Type,
    ScimResourceInput Input
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimBulkCreate);
}
