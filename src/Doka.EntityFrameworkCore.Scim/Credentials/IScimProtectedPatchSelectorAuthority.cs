namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Authorizes comparisons against never-returned fields in a PATCH selector on a single resource.</summary>
[PublicAPI]
public interface IScimProtectedPatchSelectorAuthority
{
    /// <summary>Checks an exact schema and field path for the authenticated actor, tenant, source and resource.
    /// The provider checks both the protected ancestor and the fields used by the selector. No attribute value or
    /// filter literal is supplied.</summary>
    bool CanCompare(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition resourceType,
        string resourceId,
        string schemaId,
        string attributePath
    );
}
