namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Releases specific context values for observable use in an assignment decision by this actor.</summary>
[PublicAPI]
public interface IScimPasswordContextGrant
{
    /// <summary>Checks an effective userName or emails.value in the current inventory.</summary>
    bool Allows(
        ScimProvisioningScope scope,
        string path,
        string value
    );

    /// <summary>Supplies explicitly configured service names for this inventory and actor.</summary>
    IReadOnlyList<string> GetServiceNames(
        ScimProvisioningScope scope
    );
}
