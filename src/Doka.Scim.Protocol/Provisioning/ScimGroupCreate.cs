namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Core identity fields for a new SCIM group.</summary>
[PublicAPI]
public sealed record ScimGroupCreate(
    string DisplayName,
    string? ExternalId = null
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimGroupCreate);
}
