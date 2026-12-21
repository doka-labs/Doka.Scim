namespace Doka.Scim.Protocol.Mapping;

/// <summary>One authorized input to a field-ownership rule, already converted to the host field type.</summary>
[PublicAPI]
public sealed record ScimProfileContribution(
    string Source,
    string UserId,
    long LinkRevision,
    long ResourceRevision,
    JsonElement Value
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimProfileContribution);
}
