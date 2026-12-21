namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Provides atomic resource creation and subject binding for authorized /Me registrations.</summary>
[PublicAPI]
public interface IScimSubjectCreationStore
{
    /// <summary>
    ///     Creates a resource and claims the trusted subject in the same commit, or rejects an occupied binding.
    /// </summary>
    Task<ScimResourceSnapshot> CreateForSubjectAsync(
        ScimProvisioningScope scope,
        string subjectKey,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Resolves the existing /Me-created resource ID for a host-authorized subject, source, tenant and type.
    /// </summary>
    Task<string?> FindSubjectResourceIdAsync(
        ScimProvisioningScope scope,
        string subjectKey,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    );
}
