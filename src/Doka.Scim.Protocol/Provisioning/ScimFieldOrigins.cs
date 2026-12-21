namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The fields of one resource whose current value a channel wrote.</summary>
/// <param name="ResourceId">The SCIM id of the resource.</param>
/// <param name="Paths">The SCIM PATCH paths of the fields, such as <c>name.givenName</c>.</param>
internal sealed record ScimFieldOrigins(
    string ResourceId,
    ImmutableArray<string> Paths
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimFieldOrigins);
}
