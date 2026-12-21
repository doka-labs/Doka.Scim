namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Authorizes the release of custom protected fields and accepts metadata-only disclosure evidence.</summary>
[PublicAPI]
public interface IScimCustomFieldDisclosure : IScimDisclosurePolicyRevision
{
    /// <summary>Checks an individual qualified field for the actor, resource, source and tenant.</summary>
    bool CanRead(
        ScimProvisioningScope scope,
        string resourceId,
        string schemaId,
        string attributePath
    );

    /// <summary>Accepts a disclosure event before the value is released. An exception prevents the release.</summary>
    void Record(
        ScimProvisioningScope scope,
        string resourceId,
        string schemaId,
        string attributePath
    );
}
