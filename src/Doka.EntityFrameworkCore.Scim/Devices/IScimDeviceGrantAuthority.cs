namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Trusted host authorization for SCIM device ownership metadata administration.</summary>
[PublicAPI]
public interface IScimDeviceGrantAuthority
{
    /// <summary>Authorizes the scoped management action and any exception to creator-only administration.</summary>
    bool CanManage(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        string targetActor,
        bool actingAsCreator,
        ScimDeviceDelegatedOperations newRights,
        string reason,
        string policyGeneration
    );

    /// <summary>Authorizes the requested methods and manual hold.
    /// Hosts can distinguish pausing and resuming while retaining their existing management policy.</summary>
    bool CanChangeGrant(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        string targetActor,
        bool actingAsCreator,
        ScimDeviceDelegatedOperations newRights,
        bool paused,
        string reason,
        string policyGeneration
    ) => CanManage(
        scope,
        type,
        resourceId,
        targetActor,
        actingAsCreator,
        newRights,
        reason,
        policyGeneration);

    /// <summary>Authorizes the named independent administrative basis, including its scope, methods and manual
    /// hold.</summary>
    bool CanManageAdministrativeBasis(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        string targetActor,
        string basisId,
        ScimDeviceDelegatedOperations newRights,
        bool paused,
        string reason,
        string policyGeneration
    ) => false;
}
