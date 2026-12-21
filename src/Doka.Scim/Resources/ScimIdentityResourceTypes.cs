namespace Doka.Scim;

/// <summary>Default provisionable identity resource types.</summary>
[PublicAPI]
public static class ScimIdentityResourceTypes
{
    /// <summary>Gets the user resource type including its optional enterprise attributes.</summary>
    public static ScimResourceTypeDefinition User { get; } = new(
        ScimResourceTypeNames.User,
        "/Users",
        ScimIdentitySchemas.User,
        [new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, false)])
    {
        Description = "A provisioned user account.",
    };

    /// <summary>Gets the group resource type.</summary>
    public static ScimResourceTypeDefinition Group { get; } =
        new(ScimResourceTypeNames.Group, "/Groups", ScimIdentitySchemas.Group)
        {
            Description = "A group of SCIM resources.",
        };
}
