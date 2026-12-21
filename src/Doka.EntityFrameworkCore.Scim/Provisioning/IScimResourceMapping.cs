namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stages same-context application effects for a validated resource change.</summary>
[PublicAPI]
public interface IScimResourceMapping<in TContext>
    where TContext : DbContext
{
    /// <summary>
    ///     Stages the change in the current transaction. Creation has no previous state and deletion has no resulting
    ///     state.
    /// </summary>
    Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after,
        CancellationToken cancellationToken
    );
}
