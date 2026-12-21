namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Grants the additional right to disclose a specific returnable credential, after ordinary object and field
/// authorization.</summary>
[PublicAPI]
public interface IScimDeviceCredentialDisclosure : IScimDisclosurePolicyRevision
{
    /// <summary>Checks the effective actor, tenant, source, resource and qualified sensitive attribute.</summary>
    /// <remarks>Collection inference requires an independent grant covering every resource in the authorized
    /// inventory.</remarks>
    bool CanRead(
        ScimProvisioningScope scope,
        string resourceId,
        string schemaId,
        string attribute
    );

    /// <summary>Authorizes filtering, counting, sorting and cursor inference for every visible object in the specified
    /// inventory.
    /// A null list represents the entire source inventory.</summary>
    bool CanQuery(
        ScimProvisioningScope scope,
        string schemaId,
        string attribute,
        IReadOnlyCollection<string>? allowedIds
    ) => false;

    /// <summary>Confirms a prearranged, externally authenticated enrollment agreement for this actor and endpoint. The
    /// recipient can identify the created resource and retrieve its token by a separately authorized read.</summary>
    bool HasAgreedTokenRetrieval(
        ScimProvisioningScope scope,
        string resourceId
    ) => false;
}
