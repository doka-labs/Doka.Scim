namespace Doka.Scim.Protocol.Mapping;

/// <summary>
///     Distinguishes a local override from an absent override even for null, zero or an empty collection.
/// </summary>
[PublicAPI]
public readonly record struct ScimLocalOverride<TValue>(
    bool IsSet,
    TValue? Value
);
