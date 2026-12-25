namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountMapping<TContext>
{
    /// <summary>Takes the current status of the source User and decides whether its contributions count.</summary>
    internal void UpdateSource(
        ScimAccountLink link,
        bool? active,
        long revision,
        string operation,
        ScimProvisioningScope scope
    )
    {
        EnsureGeneration(link.Generation, link.PolicyFingerprint);
        var reason = PauseReason(active, link.PauseReason);
        if (link.SourceRevision == 0
            || link.Active != active
            || link.PauseReason != reason)
        {
            link.SourceRevision = revision;
        }

        link.PauseReason = reason;
        link.Active = active;
        if (link is { Detached: false, Deleted: false })
        {
            link.LastActor = scope.ActorId;
            link.LastOperation = operation;
        }
    }

    /// <summary>
    ///     Returns why the contributions of a source pause. A pause that only the rule for a missing <c>active</c>
    /// made is computed anew each time, so a new generation can end it.
    /// </summary>
    internal ScimAccountPauseReason PauseReason(
        bool? active,
        ScimAccountPauseReason previous
    ) => active switch
    {
        true => ScimAccountPauseReason.None,
        false when Policy.PauseWhenInactive => ScimAccountPauseReason.SourceInactive,
        false => ScimAccountPauseReason.None,
        null when Policy.RetainPauseWhenMissing
            && previous is ScimAccountPauseReason.SourceInactive or ScimAccountPauseReason.RetainedAfterRemoval =>
            ScimAccountPauseReason.RetainedAfterRemoval,
        null when Policy.IncludeWhenMissing => ScimAccountPauseReason.None,
        null => ScimAccountPauseReason.MissingStatus,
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

        await EnsureTargetRulesAsync(db, cancellationToken)
            .ConfigureAwait(false);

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
            PolicyFingerprint = Policy.Fingerprint,
        };

        Add(db, row);

        return row;
    }

    /// <summary>
    ///     Refuses the first link of a user while the accounts of the target follow other rules of the same
    ///     generation. The user has no stored rules of its own yet that could show the difference.
    /// </summary>
    private async Task EnsureTargetRulesAsync(
        TContext db,
        CancellationToken cancellationToken
    )
    {
        var scope = TargetScopeKey;
        var generation = Policy.Generation;
        var stored = await db
            .Set<ScimAccountRecord>()
            .AsNoTracking()
            .Where(account => account.TargetScopeKey == scope && account.Generation == generation)
            .OrderBy(account => account.Id)
            .Select(account => account.PolicyFingerprint)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (stored is not null)
        {
            EnsureRules(stored);
        }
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
