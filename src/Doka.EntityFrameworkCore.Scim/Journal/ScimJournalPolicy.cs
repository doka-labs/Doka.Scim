namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Trusted host audit configuration. The built-in policy retains metadata and grants no audit reads or
///     administration.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public class ScimJournalPolicy
{
    /// <summary>Grants the administrative or audit operation to the attributed caller.</summary>
    public virtual bool Allows(
        ScimProvisioningScope scope,
        ScimJournalAction permission,
        string? resourceType,
        string? resourceId
    )
    {
        ArgumentNullException.ThrowIfNull(scope);

        return false;
    }

    /// <summary>Releases one registered ordinary leaf for storage on a committed field change.</summary>
    public virtual bool CaptureValue(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string schemaId,
        string path
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(schemaId);
        ArgumentNullException.ThrowIfNull(path);

        return false;
    }

    /// <summary>Releases a changed path name to the current audit caller.</summary>
    public virtual bool ReadPath(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId,
        string path
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(resourceId);
        ArgumentNullException.ThrowIfNull(path);

        return false;
    }

    /// <summary>Releases references to associated local or external mapping work.</summary>
    public virtual bool ReadMappings(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(resourceId);

        return false;
    }

    /// <summary>Additionally releases retained values of this path to the current audit caller.</summary>
    public virtual bool ReadValue(
        ScimProvisioningScope scope,
        string resourceType,
        string resourceId,
        string path
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(resourceId);
        ArgumentNullException.ThrowIfNull(path);

        return false;
    }
}
