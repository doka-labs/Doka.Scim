namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Explicit grant and capability check for irreversible-effect remediation under the host's current policy.
/// </summary>
[PublicAPI]
public interface IScimRecoveryCompensation<in TContext>
    where TContext : DbContext
{
    /// <summary>
    ///     Checks authorization, prior target disposition, replacement identity and available capabilities. Returns
    ///     only
    ///     reason codes for missing prerequisites.
    /// </summary>
    Task<IReadOnlyList<string>> CheckCompensationAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimResumeTarget target,
        CancellationToken cancellationToken
    );
}
