namespace Doka.Scim.Protocol.Provisioning;

/// <summary>One resource with the fields whose current value a channel wrote.</summary>
/// <param name="ResourceId">The SCIM id of the resource.</param>
/// <param name="Fields">The fields in the form of the channel configuration.</param>
internal sealed record ScimFieldOrigins(
    string ResourceId,
    ImmutableArray<ScimChannelField> Fields
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimFieldOrigins);
}
