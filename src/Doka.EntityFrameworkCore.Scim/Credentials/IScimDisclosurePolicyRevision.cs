namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Identifies the complete effective independently authorized release policy.</summary>
[PublicAPI]
public interface IScimDisclosurePolicyRevision
{
    /// <summary>Gets a stable nonsecret revision of every object and field decision in this scope. Change the revision
    /// before changed decisions become observable. Keep the decisions and revision consistent for each operation and
    /// across replicas.</summary>
    string GetRevision(
        ScimProvisioningScope scope
    );
}
