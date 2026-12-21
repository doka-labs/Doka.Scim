namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Applies an authorized account projection in the selected database transaction.</summary>
[PublicAPI]
public interface IScimAccountHost<in TContext> : IScimAccountBinding<TContext>
    where TContext : DbContext
{
    /// <summary>Stages provider-owned rights deltas, administrative status and optional lifecycle action
    /// atomically.</summary>
    Task ApplyAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountProjection projection,
        CancellationToken cancellationToken
    );
}
