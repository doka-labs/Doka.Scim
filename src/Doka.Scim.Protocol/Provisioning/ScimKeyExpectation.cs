namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     A customer key and the resource it selected, or no resource for a creation or for a key that must select none.
/// </summary>
internal sealed record ScimKeyExpectation(
    ScimResourceTypeDefinition Type,
    ScimChannelKey Key,
    string Value,
    string? Id
)
{
    /// <summary>
    ///     Gets whether the key must select no resource of the type, because one of them would come before the
    ///     resource of another type that the channel chose.
    /// </summary>
    internal bool IsAbsent { get; init; }

    /// <summary>Returns the type name without the key.</summary>
    public override string ToString() => nameof(ScimKeyExpectation);
}
