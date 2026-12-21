namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Authorizes the named profile mapping and its actor to resolve one employee's manager and read the manager's
/// displayName.</summary>
[PublicAPI]
public interface IScimProfileManagerAccess
{
    /// <summary>Checks the employee relationship and the manager object and field in the indicated source of the
    /// actor's tenant.</summary>
    Task<bool> CanReadAsync(
        ScimProvisioningScope actor,
        ScimProfileManagerRecipient recipient,
        string sourceId,
        string employeeId,
        ScimResourceTypeDefinition managerType,
        string managerId,
        CancellationToken cancellationToken
    );
}
