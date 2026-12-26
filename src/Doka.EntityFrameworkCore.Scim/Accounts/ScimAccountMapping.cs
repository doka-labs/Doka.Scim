namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Projects resource and membership changes for one authorized tenant and host target.</summary>
[PublicAPI]
public sealed partial class ScimAccountMapping<TContext> : IScimResourceMapping<TContext>,
    IScimMembershipMapping<TContext>
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly ScimGroupRightIndex _groupRights;

    /// <summary>Creates a projection for one policy generation and its host.</summary>
    public ScimAccountMapping(
        ScimAccountPolicy policy,
        IScimAccountHost<TContext> host,
        TimeProvider clock
    ) : this(
        policy ?? throw new ArgumentNullException(nameof(policy)),
        host,
        clock,
        new ScimGroupRightIndex(policy)) { }

    internal ScimAccountMapping(
        ScimAccountPolicy policy,
        IScimAccountHost<TContext> host,
        TimeProvider clock,
        ScimGroupRightIndex groupRights
    )
    {
        if (policy.LeadingTenant is { } leader
            && (policy.LeadingSource is null || !policy.Covers(leader)))
        {
            throw new ArgumentException(
                "The leading tenant needs a leading source and must be the home tenant or a linked tenant.",
                nameof(policy));
        }

        Policy = policy;
        Host = host ?? throw new ArgumentNullException(nameof(host));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _groupRights = groupRights;
    }

    internal IScimProfileManagerAccess? ManagerAccess { get; init; }
    internal IScimManagedProfile<TContext>? Profile { get; init; }
    internal ScimAccountPolicy Policy { get; }
    internal IScimAccountHost<TContext> Host { get; }

    /// <inheritdoc />
    public async Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimMembershipChangeSet changes,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(changes);
        if (!Policy.Covers(scope.TenantId))
        {
            return;
        }

        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var batch in changes.Derived.Chunk(128))
        {
            await StageMembershipBatchAsync(context, scope, batch, changed, cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var ids in changed
            .Order(StringComparer.Ordinal)
            .Chunk(128))
        {
            var accounts = context.Set<ScimAccountRecord>();
            var links = context.Set<ScimAccountLink>();
            var rights = context.Set<ScimAccountRight>();
            await accounts
                .AsTracking()
                .Where(row => ids.Contains(row.Id))
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);

            await links
                .AsTracking()
                .Where(row => row.AccountId != null && ids.Contains(row.AccountId))
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);

            await rights
                .AsTracking()
                .Where(row => ids.Contains(row.AccountId))
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);

            var localAccounts = accounts.Local;
            var localLinks = links.Local;
            var localRights = rights.Local;
            foreach (var id in ids)
            {
                var account = localAccounts.FindEntry(id)
                        ?.Entity
                    ?? throw new InvalidOperationException("The linked account incarnation could not be located.");

                await ProjectTrackedAsync(
                        context,
                        scope,
                        account,
                        changes.OperationId,
                        "membership",
                        false,
                        localLinks,
                        localRights,
                        ScimAccountProjectionOptions.None,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async Task StageAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceChange change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(change);
        var type = change.Type;
        if (!Policy.Covers(scope.TenantId)
            || type.BaseSchema.Id != ScimIdentitySchemas.User.Id)
        {
            return;
        }

        var user = change.ResourceId;
        var entry = context
            .ChangeTracker
            .Entries<ScimJournalEntry>()
            .Single(e => e.State == EntityState.Added
                && e.Entity.ResourceId == user
                && e.Entity.TenantId == scope.TenantId
                && e.Entity.SourceId == scope.SourceId
                && e.Entity.ResourceType == type.Name)
            .Entity;

        var operation = entry.OperationId;
        var link = await LinkAsync(context, scope, user, operation, cancellationToken)
            .ConfigureAwait(false);

        if (change.After is not { } after)
        {
            await DisconnectAsync(context, scope, link, entry, operation, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        bool? active = after.Resource.TryGetProperty(ScimAttributeNames.Active, out var attribute)
            ? attribute.GetBoolean()
            : null;

        var oldActive = link.Active;
        var wasPaused = link.Paused;
        UpdateSource(link, active, after.Revision, operation, scope);
        if (!Bound(link))
        {
            Approve(context, link);
            await RelinkAsync(
                    context,
                    scope,
                    type,
                    link,
                    operation,
                    after,
                    cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        Approve(context, link);
        if (oldActive != active
            || wasPaused != link.Paused
            || Profile?.Releases(scope.SourceId) == true)
        {
            await ProjectSourceChangeAsync(
                    context,
                    scope,
                    link,
                    new SourceChange(operation, oldActive, active, wasPaused, after),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Links an unbound source user again when the policy relinks it: to the account of a linked user with the
    ///     same takeover key, or else to the account the host resolves.
    /// </summary>
    private async Task RelinkAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimAccountLink link,
        string operation,
        ScimResourceSnapshot after,
        CancellationToken cancellationToken
    )
    {
        if (link.Deleted
            || (link.Detached && !Policy.AutomaticallyRelink)
            || await TakeOverAsync(
                    context,
                    scope,
                    type,
                    link,
                    operation,
                    after,
                    cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        var identity = await Host
            .ResolveAsync(context, scope, Policy.Target, link.UserId, cancellationToken)
            .ConfigureAwait(false);

        if (identity is not null)
        {
            await AttachAsync(
                    context,
                    scope,
                    link,
                    identity,
                    operation,
                    after,
                    false,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Projects the bound account after its source changed status, pause state or released profile
    /// fields.</summary>
    private async Task ProjectSourceChangeAsync(
        TContext context,
        ScimProvisioningScope scope,
        ScimAccountLink link,
        SourceChange change,
        CancellationToken cancellationToken
    )
    {
        var account = await AccountAsync(context, BoundAccount(link), cancellationToken)
            .ConfigureAwait(false);

        if (change.OldActive != change.Active
            && IsLeader(link))
        {
            var (desired, origin) = (change.Active, Policy.RemovedActiveStatus) switch
            {
                ({ } supplied, _) => (supplied, ScimAccountStatusOrigin.SourceValue),
                (null, { } replaced) => (replaced, ScimAccountStatusOrigin.RemovedActiveRule),
                _ => (account.Desired, ScimAccountStatusOrigin.Retained),
            };

            account.Desire(desired, origin, change.After.Revision);
        }

        await ProjectAsync(
                context,
                scope,
                account,
                change.Operation,
                change.OldActive == change.Active && change.WasPaused == link.Paused
                    ? "profile"
                    : "status",
                false,
                new ScimAccountProjectionOptions(Incoming: change.After),
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal static string RightKey(
        string link,
        ScimGroupRight rule
    ) => ScimIdentityReservation.KeyFor(
        link,
        rule.GroupId,
        ScimIdentityReservation.KeyFor(rule.MappingId, rule.Right, ""));

    private bool IsLeader(
        ScimAccountLink link
    ) => Policy.Leads(link.Tenant, link.Source);

    private static bool Bound(
        ScimAccountLink link
    ) => link is { AccountId: not null, Detached: false, Deleted: false };

    /// <summary>Returns the account of a link that the caller found bound.</summary>
    private static string BoundAccount(
        ScimAccountLink link
    ) => link.AccountId ?? throw new InvalidOperationException("The account link is bound to no account.");

    /// <summary>
    ///     Refuses work on a row of another generation, and on a row whose rules differ from the configured rules of
    ///     the same generation. A rule that is missing by mistake must not act like an approved removal.
    /// </summary>
    private void EnsureGeneration(
        long generation,
        string fingerprint
    )
    {
        if (generation != Policy.Generation)
        {
            throw new InvalidOperationException(
                "The account mapping generation requires an authorized reconciliation.");
        }

        EnsureRules(fingerprint);
    }

    /// <summary>Refuses rules that changed without a new generation.</summary>
    internal void EnsureRules(
        string fingerprint
    )
    {
        if (fingerprint != Policy.Fingerprint)
        {
            throw new InvalidOperationException("Account rules changed without an authorized new generation.");
        }
    }

    private static void Approve(
        DbContext db,
        object row
    )
    {
        var entry = db.Entry(row);
        entry.DetectChanges();
        db
            .GetService<ScimCreateSession>()
            .Approve(entry);
    }

    private static void Add(
        DbContext db,
        object row
    ) => db
        .GetService<ScimCreateSession>()
        .Approve(db.Add(row));

    private static void Remove(
        DbContext db,
        object row
    ) => db
        .GetService<ScimCreateSession>()
        .Approve(db.Remove(row));

    private static void AddRight(
        DbContext db,
        string id,
        ScimAccountLink link,
        ScimGroupRight rule,
        bool direct
    )
    {
        Add(
            db,
            new ScimAccountRight(
                id: id,
                accountId: BoundAccount(link),
                linkId: link.Id,
                groupId: rule.GroupId,
                mappingId: rule.MappingId,
                right: rule.Right)
            {
                Direct = direct,
                Generation = link.Generation,
                LinkRevision = link.Revision,
            });
    }

    private static IEnumerable<TEntity> CurrentByForeignKey<TEntity>(
        LocalView<TEntity> local,
        string property,
        string id
    )
        where TEntity : class => local
        .GetEntries(property, id)
        .Where(entry => entry.State != EntityState.Deleted)
        .Select(entry => entry.Entity);

    /// <summary>The source status and pause state before an update, with the updated resource.</summary>
    private readonly record struct SourceChange(
        string Operation,
        bool? OldActive,
        bool? Active,
        bool WasPaused,
        ScimResourceSnapshot After
    );
}
