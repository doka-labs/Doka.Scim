namespace Doka.Scim.Protocol.Rest;

/// <summary>The fields that exist for the channel of a merge patch: those it may read or write.</summary>
/// <param name="Exists">Whether the channel may read or write a field, by schema and attribute path.</param>
/// <param name="IsHiddenElement">
///     Whether an element of a typed attribute, by schema and attribute name, is of a type value the channel may
///     neither read nor write, or null when it may access every element.
/// </param>
/// <param name="KeyField">The customer path of the key, whose value the request already names.</param>
internal sealed record ScimRestFieldAccess(
    Func<string, string, bool> Exists,
    Func<string, string, JsonNode?, bool>? IsHiddenElement,
    ImmutableArray<string> KeyField
)
{
    /// <summary>Reads the fields of the collection that exist for the caller.</summary>
    internal static ScimRestFieldAccess For(
        ScimRestResource resource,
        ScimProvisioningAccess access
    ) => new(
        (schema, path) => access.CanReadField(schema, path) || access.CanWriteField(schema, path),
        ScimChannelElements.HiddenElements(access.Scope, resource.Type),
        resource.KeyField);
}
