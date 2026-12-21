namespace Doka.Scim.Protocol.Provisioning;

/// <summary>A committed resource and the store revision from the same transactional view.</summary>
[PublicAPI]
public sealed record ScimResourceSnapshot(
    JsonElement Resource,
    long Revision
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimResourceSnapshot);
}
