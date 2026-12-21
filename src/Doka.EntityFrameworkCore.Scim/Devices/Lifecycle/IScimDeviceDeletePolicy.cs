namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Resolves current ownership from trusted host data and stages only reversible host changes in the active
/// transaction.</summary>
[PublicAPI]
public interface IScimDeviceDeletePolicy<in TContext>
    where TContext : DbContext
{
    /// <summary>Returns a durable decision reference correlated to the precise operation, or null when no decision is
    /// proved.
    /// Additional external effects must be returned as RequiresBackend. Independent local and foreign contributions
    /// remain intact.</summary>
    Task<ScimDeviceDeleteAssessment?> StageAsync(
        TContext context,
        ScimDeviceDeleteIntent intent,
        CancellationToken cancellationToken
    );
}
