namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stages authorized application changes for a membership mutation in the provider transaction.</summary>
/// <typeparam name="TContext">The application's EF Core context.</typeparam>
[PublicAPI]
public interface IScimMembershipMapping<in TContext>
    where TContext : DbContext
{
    /// <summary>Stages local changes using scoped edge deltas and their transitive effects.</summary>
    Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimMembershipChangeSet changes,
        CancellationToken cancellationToken
    );
}
