namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Trusted host boundary for authoritative permanent retirement and explicitly authorized
/// corrections.</summary>
[PublicAPI]
public interface IScimDeviceCreatorLifecycleAuthority
{
    /// <summary>Confirms the authenticated administrator, precise stable creator incarnation, authoritative revision,
    /// evidence and current policy against host-owned records. The stored creator identity must belong to this
    /// incarnation. An administrator role alone cannot
    /// establish this association. A correction requires specific authorization to lift this retirement hold.
    /// Both the preflight and transactional check must be side-effect free and consult current authorization.</summary>
    Task<bool> AuthorizeAsync(
        ScimProvisioningScope scope,
        ScimDeviceCreatorDecision decision,
        CancellationToken cancellationToken
    );
}
