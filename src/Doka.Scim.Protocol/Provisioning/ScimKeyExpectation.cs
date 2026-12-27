namespace Doka.Scim.Protocol.Provisioning;

/// <summary>A customer key and the resource it selected, or no resource for a creation.</summary>
internal sealed record ScimKeyExpectation(
    ScimResourceTypeDefinition Type,
    ScimChannelKey Key,
    string Value,
    string? Id
)
{
    /// <summary>Returns the type name without the key.</summary>
    public override string ToString() => nameof(ScimKeyExpectation);
}
