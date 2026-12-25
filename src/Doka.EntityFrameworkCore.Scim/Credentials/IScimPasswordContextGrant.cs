namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Releases further context values for observable use in an assignment decision by this actor.</summary>
/// <remarks>The <c>userName</c> of the written User is always compared and needs no release.</remarks>
[PublicAPI]
public interface IScimPasswordContextGrant
{
    /// <summary>Checks an effective <c>emails.value</c> of the written User.</summary>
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
