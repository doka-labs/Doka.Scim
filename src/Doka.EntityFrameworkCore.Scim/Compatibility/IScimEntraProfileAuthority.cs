namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Host authorization for compatibility configuration, protected diagnostics and agreed write
/// failures.</summary>
[PublicAPI]
public interface IScimEntraProfileAuthority
{
    /// <summary>Authorizes the administrator to configure this connection within the specified inventory.</summary>
    bool CanManage(
        ScimProvisioningScope administrator,
        string connectionId
    );

    /// <summary>Authorizes disclosure of an affected resource identifier in the protected configuration
    /// result.</summary>
    bool CanInspect(
        ScimProvisioningScope administrator,
        ScimEntraConflict rule,
        string resourceId
    );

    /// <summary>
    /// Returns the agreed client-safe detail text of the write error for this rule, or <see langword="null" /> to
    /// disclose no more than the general text of the provider. Input and other resource IDs must remain private.
    /// The provider sets the status and the error type of the rule itself.
    /// </summary>
    string? DescribeWriteConflict(
        ScimEntraConflict rule
    );
}
