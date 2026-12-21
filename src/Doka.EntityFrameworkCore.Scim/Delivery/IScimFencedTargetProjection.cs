namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Application-owned target checks and projections executed in the target database transaction.</summary>
[PublicAPI]
public interface IScimFencedTargetProjection<in TContext>
    where TContext : DbContext
{
    /// <summary>
    ///     Checks current tenant, source, resource, target link, generation, schema fields and ownership for the
    ///     specific
    ///     target operation.
    /// </summary>
    Task<bool> IsAuthorizedAsync(
        TContext context,
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Checks an explicit recipient-side grant to resume the requested named management decision under the
    ///     configured
    ///     release.
    /// </summary>
    bool CanManageResumption(
        ScimProvisioningScope administrator,
        ScimResumeTarget target,
        string mapping,
        string resourceType
    ) => false;

    /// <summary>Checks application-specific target bindings before a new effect in the serializable target
    /// transaction.</summary>
    /// <remarks>The receiver always checks current resource and field authorization. A matching existing receipt can
    /// confirm a replay
    /// without reapplying the operation. Implementations with incarnation or assignment pins must verify them before
    /// the first effect.</remarks>
    Task<bool> CanApplyAsync(
        TContext context,
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    ) => Task.FromResult(true);

    /// <summary>Stages normal reversible application changes, preserving nonowned values, local overrides and security
    /// locks.</summary>
    Task ApplyAsync(
        TContext context,
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    );

    /// <summary>Confirms a verified target outcome for the current normal operation within the target commit
    /// boundary.</summary>
    Task<ScimTargetEvidence?> VerifyAsync(
        TContext context,
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Resolves all current recovery grants, ownership, incarnation, input dependencies and outstanding obligations
    ///     from authoritative sources.
    /// </summary>
    Task<bool> AuthorizeRepairAsync(
        TContext context,
        ScimRepairRequest request,
        CancellationToken cancellationToken
    );

    /// <summary>Stages repaired redelivery, current owned-state reconciliation, or safe cancellation according to the
    /// request.</summary>
    Task RepairAsync(
        TContext context,
        ScimRepairRequest request,
        IReadOnlyList<ScimRepairItem> inputs,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Verifies the actual effective state, preserved local ownership and completion of nonreplaceable obligations
    ///     before proof is issued.
    /// </summary>
    Task<ScimTargetEvidence?> VerifyRepairAsync(
        TContext context,
        ScimRepairRequest request,
        CancellationToken cancellationToken
    );

    /// <summary>Checks a principal's explicit recovery administration grant at this target.</summary>
    bool CanManage(
        ScimProvisioningScope administrator,
        ScimTargetOperation operation
    );
}
