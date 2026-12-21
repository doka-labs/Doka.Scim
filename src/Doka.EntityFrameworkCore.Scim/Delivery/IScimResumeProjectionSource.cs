namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Host's current authorization, ownership and reversible policy operation for one external target
/// area.</summary>
[PublicAPI]
public interface IScimResumeProjectionSource<in TStore>
    where TStore : DbContext
{
    /// <summary>Checks an explicit live host grant for the operator and decision before disclosing state.</summary>
    Task<bool> CanManageAsync(
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Inspects current decision, linked incarnation, target revision, configuration, local overrides and
    ///     obligations
    ///     without mutation.
    /// </summary>
    Task<ScimResumeAnalysis> InspectAsync(
        TStore db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    );

    /// <summary>Stages only the named correction and computes the newly owned target values in the provider
    /// transaction.</summary>
    Task<ScimResumeProjection> StageAsync(
        TStore db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        ScimResumeAnalysis current,
        CancellationToken cancellationToken
    );
}
