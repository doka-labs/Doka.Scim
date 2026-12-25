namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stages same-context application effects for a validated resource change.</summary>
[PublicAPI]
public interface IScimResourceMapping<in TContext>
    where TContext : DbContext
{
    /// <summary>
    ///     Stages the change in the current transaction. Several mappings of one store run in registration order, and
    ///     the first one that throws rolls the whole write back.
    /// </summary>
    Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceChange change,
        CancellationToken cancellationToken
    );
}
