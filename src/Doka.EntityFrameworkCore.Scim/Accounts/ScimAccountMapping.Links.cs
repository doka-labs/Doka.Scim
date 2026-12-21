namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountMapping<TContext>
{
    internal void UpdateSource(
        ScimAccountLink link,
        bool? active,
        string operation,
        ScimProvisioningScope scope
    )
    {
        EnsureGeneration(link.Generation);
        link.Paused = Paused(active, link.Paused);
        link.Active = active;
        if (link is { Detached: false, Deleted: false })
        {
            link.LastActor = scope.ActorId;
            link.LastOperation = operation;
        }
    }

    internal bool Paused(
        bool? active,
        bool previous
    ) => active switch
    {
        true => false,
        false => Policy.PauseWhenInactive,
        null => (Policy.RetainPauseWhenMissing && previous) || !Policy.IncludeWhenMissing,
    };

    internal (string Resource, string Link) LockKeys(
        ScimProvisioningScope scope,
        string user
    )
    {
        var resource = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, user);
        return (resource, ScimIdentityReservation.KeyFor(Policy.Target, scope.TenantId, resource));
    }

    internal async Task<ScimAccountLink?> FindLinkAsync(
        TContext db,
        ScimProvisioningScope scope,
        string user,
        CancellationToken cancellationToken
    ) => await FindTrackedAsync(
            db.Set<ScimAccountLink>(),
            LockKeys(scope, user)
                .Link,
            cancellationToken)
        .ConfigureAwait(false);

    internal static async Task<TEntity?> FindTrackedAsync<TEntity>(
        DbSet<TEntity> rows,
        string id,
        CancellationToken cancellationToken
    )
        where TEntity : class, IScimAccountState => rows.Local.FindEntry(id)
            ?.Entity
        ?? await rows
            .AsTracking()
            .SingleOrDefaultAsync(row => EF.Property<string>(row, "Id") == id, cancellationToken)
            .ConfigureAwait(false);

    internal async Task<ScimAccountLink> LinkAsync(
        TContext db,
        ScimProvisioningScope scope,
        string user,
        string operation,
        CancellationToken cancellationToken
    )
    {
        var existing = await FindLinkAsync(db, scope, user, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return existing;
        }

        var keys = LockKeys(scope, user);
        var row = new ScimAccountLink(
            id: keys.Link,
            subjectKey: keys.Resource,
            userId: user,
            target: Policy.Target,
            tenant: scope.TenantId,
            source: scope.SourceId,
            lastActor: scope.ActorId,
            lastOperation: operation)
        {
            Revision = 0,
            Generation = Policy.Generation,
        };

        Add(db, row);

        return row;
    }

    internal static async Task<ScimAccountRecord> AccountAsync(
        TContext db,
        string id,
        CancellationToken cancellationToken
    ) => await FindTrackedAsync(db.Set<ScimAccountRecord>(), id, cancellationToken)
            .ConfigureAwait(false)
        ?? throw new InvalidOperationException("The linked account incarnation could not be located.");

    private static async Task<ScimAccountRight[]> RowsAsync(
        TContext db,
        ScimAccountLink link,
        CancellationToken cancellationToken
    )
    {
        await db
            .Set<ScimAccountRight>()
            .AsTracking()
            .Where(r => r.LinkId == link.Id)
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        return CurrentByForeignKey(
                db.Set<ScimAccountRight>()
                    .Local,
                nameof(ScimAccountRight.LinkId),
                link.Id)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
