namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stages application changes in the same context and transaction as a new SCIM resource.</summary>
/// <typeparam name="TContext">The application's registered relational context.</typeparam>
[PublicAPI]
public interface IScimCreateMapping<in TContext>
    where TContext : DbContext
{
    /// <summary>
    ///     Applies the selected resource fields to tracked application entities before the provider saves the
    ///     operation.
    /// </summary>
    Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimStoredResource resource,
        CancellationToken cancellationToken
    );
}
