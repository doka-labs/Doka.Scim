namespace Doka.Scim.Protocol.Delivery;

/// <summary>Trusted host authorizer and target reconciliation boundary.</summary>
[PublicAPI]
public interface IScimTargetAdministration
{
    /// <summary>
    ///     Checks current administrative authority in the tenant, source, recipient, mapping and object context.
    /// </summary>
    bool CanInspect(
        ScimProvisioningScope administrator,
        ScimTargetOperation operation
    );

    /// <summary>Checks the stronger grant to reconcile a target-side outcome.</summary>
    bool CanReconcile(
        ScimProvisioningScope administrator,
        ScimTargetOperation operation
    );

    /// <summary>
    ///     Obtains durable proof that this exact operation has completed and earlier target effects cannot overtake it.
    /// </summary>
    Task<ScimVerifiedTargetEffect?> VerifyAppliedAsync(
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    );
}
