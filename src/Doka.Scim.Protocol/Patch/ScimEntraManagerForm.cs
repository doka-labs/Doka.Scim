namespace Doka.Scim.Protocol.Patch;

/// <summary>Reads the forms in which Entra ID names the manager of a user in a PATCH.</summary>
/// <remarks>
///     WHY: The documented Entra request uses the path <c>manager</c> without the schema URN and a list with one entry.
///     Entra also sends the plain identifier. RFC 7643 section 4.3 defines one complex value.
///     https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups
///     https://learn.microsoft.com/en-us/answers/questions/188003/scim-user-provisioning-setup-with-manager-attribut
///     https://www.rfc-editor.org/rfc/rfc7643#section-4.3
/// </remarks>
internal static class ScimEntraManagerForm
{
    /// <summary>Qualifies the path <c>manager</c> when only the Enterprise User extension defines it.</summary>
    internal static string Qualify(
        string path,
        ScimResourceTypeDefinition type
    ) => path.Equals(ScimAttributeNames.Manager, StringComparison.OrdinalIgnoreCase)
        && !type.TryResolveAttribute(null, ScimAttributeNames.Manager, null, out _)
        && type.TryResolveAttribute(ScimIdentitySchemas.EnterpriseUser.Id, ScimAttributeNames.Manager, null, out _)
            ? ScimIdentitySchemas.EnterpriseUser.Id + ":" + ScimAttributeNames.Manager
            : path;

    /// <summary>Returns the manager object for a list with one object or a plain identifier.</summary>
    /// <remarks>
    ///     WHY: A plain identifier names the whole manager, so it also clears a stored <c>$ref</c>, which would
    ///     otherwise contradict the new identifier. Every other form stays as sent and fails the schema check.
    /// </remarks>
    internal static JsonElement ReadValue(
        JsonElement value
    ) => value.ValueKind switch
    {
        JsonValueKind.Array when value.GetArrayLength() == 1 && value[0].ValueKind == JsonValueKind.Object => value[0],
        JsonValueKind.String when value.GetRequiredString()
                .Length
            > 0 => JsonSerializer.SerializeToElement(
                new JsonObject
                {
                    [ScimAttributeNames.Value] = value.GetRequiredString(),
                    [ScimAttributeNames.Ref] = null,
                }),
        _ => value,
    };
}
