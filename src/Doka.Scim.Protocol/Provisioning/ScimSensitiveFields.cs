namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimSensitiveFields
{
    /// <summary>Tells whether the field or one of its sub-attributes holds protected or write-only data.</summary>
    internal static bool IsSensitive(
        ScimAttributeDefinition field
    ) => field.RequiresProtectedStorage || field.SubAttributes.Any(IsSensitive);
}
