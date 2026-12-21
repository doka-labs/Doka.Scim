namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Core account fields for a new SCIM user.</summary>
[PublicAPI]
public sealed record ScimUserCreate(
    string UserName,
    string? ExternalId = null,
    string? DisplayName = null,
    bool? Active = null
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimUserCreate);
}
