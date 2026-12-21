namespace Doka.EntityFrameworkCore.Scim;

// WHY: The published contract is invariant; areas are registered and resolved per closed context type.
// ReSharper disable once TypeParameterCanBeVariant
/// <summary>
///     Trusted host adapter for one bounded administrative area. Apply runs inside the active provider-owned
///     transaction.
/// </summary>
[PublicAPI]
public interface IScimRecoveryArea<TContext>
    where TContext : DbContext
{
    /// <summary>Stable area identifier.</summary>
    string Area { get; }

    /// <summary>
    ///     Checks an explicit current host grant for this decision, source, tenant and target before revealing any
    ///     state.
    /// </summary>
    Task<bool> CanManageAsync(
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Reads the authoritative current identity, revisions, prerequisites, and previous-effect fence without
    ///     modifying the target.
    /// </summary>
    Task<ScimResumeAnalysis> InspectAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Checks an already staged correction. A recipient may exclude only the identified pending effect from its
    ///     prior-effect fence.
    /// </summary>
    Task<ScimResumeAnalysis> InspectPendingAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        ScimResumeResult pending,
        CancellationToken cancellationToken
    ) => InspectAsync(db, scope, target, cancellationToken);

    /// <summary>
    ///     Stages only named corrections from the current state. External effects require a durable outbox and
    ///     target-side fenced confirmation.
    /// </summary>
    Task<ScimResumeResult> ApplyAsync(
        TContext db,
        ScimProvisioningScope scope,
        Guid operationId,
        ScimResumeTarget target,
        ScimResumeAnalysis current,
        ScimResumeResult? pending,
        CancellationToken cancellationToken
    );
}
