namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimMembershipTypeKeys
{
    internal static bool IsExact(
        ScimResourceTypeDefinition type
    ) => type.BaseSchema.Id == ScimIdentitySchemas.Group.Id
        && type.TryResolveAttribute(null, ScimAttributeNames.Members, ScimAttributeNames.Type, out var field)
        && field.CaseExact == true;
}
