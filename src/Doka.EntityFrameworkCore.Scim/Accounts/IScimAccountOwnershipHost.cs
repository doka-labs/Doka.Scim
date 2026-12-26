namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Optional destructive lifecycle integration. The host checks ownership, incarnation, all dependencies and local
///     or foreign effects under the same concurrency boundary as the operation.
/// </summary>
[PublicAPI]
public interface IScimAccountOwnershipHost<in TContext>
    where TContext : DbContext
{
    /// <summary>Stages physical deletion only with a positive ownership and dependency proof. False rejects the
    /// operation.</summary>
    /// <remarks>
    ///     A restricting foreign key of the host model can refuse a staged deletion when a dependent row was committed
    ///     after this check. The store then rejects the operation in the same way as for a false result.
    /// </remarks>
    Task<bool> TryStageOwnedDeletionAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Hands <see cref="ScimAccountProjection.TransferProviderRights" /> to separately identified local ownership,
    ///     after a configured detach or a generation with <see cref="ScimWithdrawnRightsRule.Transfer" />. It runs
    ///     before the projection is applied.
    /// </summary>
    Task TransferRightsAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    );
}
