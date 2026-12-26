namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Authorized local operations for account links, status overrides and approved mapping generations.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class ScimAccountAdministration<TContext>
    where TContext : DbContext
{
    private readonly ScimAccountMapping<TContext>[] _mappings;
    private readonly EfScimStore<TContext> _store;

    /// <summary>Creates the administration on the store of the host.</summary>
    /// <param name="store">The store whose transaction carries every change.</param>
    /// <param name="mappings">
    ///     The account mappings. An operation addresses exactly one of them by tenant and target.
    /// </param>
    public ScimAccountAdministration(
        EfScimStore<TContext> store,
        IEnumerable<ScimAccountMapping<TContext>> mappings
    )
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(mappings);
        _store = store;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        _mappings = mappings.ToArray();
    }

    /// <summary>
    ///     Links a live source user to an explicitly identified account incarnation, or resumes a detached link at its
    ///     expected revision.
    /// </summary>
    public Task<long> LinkAsync(
        ScimProvisioningScope scope,
        string target,
        string userId,
        ScimAccountIdentity identity,
        long expectedLinkRevision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(identity);

        return Run(
            scope,
            target,
            "link",
            userId,
            identity,
            async (db, mapping, operation, runCancellationToken) =>
            {
                var current = await ReadSourceUserAsync(scope, userId, runCancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The selected source user is unavailable.");

                var link = await mapping
                    .LinkAsync(db, scope, userId, operation, runCancellationToken)
                    .ConfigureAwait(false);

                Match(expectedLinkRevision, link.Revision);
                bool? active = current.Resource.TryGetProperty(ScimAttributeNames.Active, out var attribute)
                    ? attribute.GetBoolean()
                    : null;

                if (link is { Detached: false, Deleted: false }
                    && link.AccountId == mapping.AccountId(identity))
                {
                    return link.Revision;
                }

                mapping.UpdateSource(link, active, current.Revision, operation, scope);
                await mapping
                    .AttachAsync(
                        db,
                        scope,
                        link,
                        identity,
                        operation,
                        null,
                        false,
                        runCancellationToken)
                    .ConfigureAwait(false);

                return link.Revision;
            },
            cancellationToken);
    }

    private async Task<ScimResourceSnapshot?> ReadSourceUserAsync(
        ScimProvisioningScope scope,
        string userId,
        CancellationToken cancellationToken
    )
    {
        var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, userId);
        var name = await SourceUsers(_store.Context, scope)
            .Where(row => row.StorageKey == key
                && row.TenantId == scope.TenantId
                && row.SourceId == scope.SourceId
                && row.Id == userId)
            .Select(row => row.ResourceType)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var type = scope.MembershipTypes.FirstOrDefault(candidate
            => candidate.Name == name && candidate.BaseSchema.Id == ScimIdentitySchemas.User.Id);

        return type is null
            ? null
            : await _store
                .GetAsync(scope, type, userId, cancellationToken)
                .ConfigureAwait(false);
    }

    internal static IQueryable<ScimResourceRecord> SourceUsers(
        TContext db,
        ScimProvisioningScope scope
    )
    {
        var inventory = ScimJournalInventory.Key(scope);
        var collation = ScimSqlCollation.Ordinal(db.Database.ProviderName);
        var types = scope
            .MembershipTypes
            .Where(type => type.BaseSchema.Id == ScimIdentitySchemas.User.Id)
            .Select(type => type.Name + "|")
            .ToArray();

        return db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.InventoryDigest == inventory
                && row.BaseSchemaId == ScimIdentitySchemas.User.Id
                && types.Contains(EF.Functions.Collate(row.ResourceType + "|", collation)));
    }

    /// <summary>Withdraws this link's grants and records an explicit suppression of automatic relinking.</summary>
    public Task<long> DetachAsync(
        ScimProvisioningScope scope,
        string target,
        string userId,
        long expectedLinkRevision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(userId);

        return Run(
            scope,
            target,
            "detach",
            userId,
            null,
            async (db, mapping, operation, runCancellationToken) =>
            {
                var link = await mapping
                        .FindLinkAsync(db, scope, userId, runCancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The selected account link is unavailable.");

                Match(expectedLinkRevision, link.Revision);
                await mapping
                    .DisconnectAsync(db, scope, link, null, operation, runCancellationToken)
                    .ConfigureAwait(false);

                return link.Revision;
            },
            cancellationToken);
    }

    /// <summary>Sets or clears the local status override. A missing expiry retains it until explicit
    /// clearance.</summary>
    public Task<long> SetStatusOverrideAsync(
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity identity,
        bool? value,
        long expectedTargetRevision,
        DateTimeOffset? expires,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(identity);

        return Run(
            scope,
            target,
            "override",
            null,
            identity,
            async (db, mapping, operation, runCancellationToken) =>
            {
                if (value is null
                    && expires.HasValue)
                {
                    throw new ArgumentException("Only a set override can have an expiry.", nameof(expires));
                }

                var account = await ScimAccountMapping<TContext>
                    .AccountAsync(db, mapping.AccountId(identity), runCancellationToken)
                    .ConfigureAwait(false);

                Match(expectedTargetRevision, account.Revision);
                account.StatusOverride = value;
                account.OverrideExpires = expires?.UtcTicks;
                account.OverrideSource = expires.HasValue
                    ? scope.SourceId
                    : null;

                account.OverrideTenant = expires.HasValue
                    ? scope.TenantId
                    : null;

                await mapping
                    .ProjectAsync(
                        db,
                        scope,
                        account,
                        operation,
                        "override",
                        false,
                        runCancellationToken)
                    .ConfigureAwait(false);

                return account.Revision;
            },
            cancellationToken);
    }

    /// <summary>Reads a source-specific link, its revision and the version of the linked target after host
    /// authorization.</summary>
    public Task<ScimAccountLinkState?> InspectAsync(
        ScimProvisioningScope scope,
        string target,
        string userId,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(scope);
        var mapping = _mappings.Single(m => m.Policy.Covers(scope.TenantId) && m.Policy.Target == target);

        return _store.RunObservationAsync<ScimAccountLinkState?>(
            scope,
            async (session, unitCancellationToken) =>
            {
                session.BeginHostMapping();
                await mapping
                    .Host
                    .AuthorizeAsync(
                        _store.Context,
                        scope,
                        target,
                        "inspect",
                        userId,
                        null,
                        unitCancellationToken)
                    .ConfigureAwait(false);

                var link = await mapping
                    .FindLinkAsync(_store.Context, scope, userId, unitCancellationToken)
                    .ConfigureAwait(false);

                if (link is null)
                {
                    return null;
                }

                var account = link.AccountId is null
                    ? null
                    : await ScimAccountMapping<TContext>
                        .AccountAsync(_store.Context, link.AccountId, unitCancellationToken)
                        .ConfigureAwait(false);

                return await StateAsync(scope, mapping, link, account, unitCancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken);
    }

    private async Task<ScimAccountLinkState> StateAsync(
        ScimProvisioningScope scope,
        ScimAccountMapping<TContext> mapping,
        ScimAccountLink link,
        ScimAccountRecord? account,
        CancellationToken cancellationToken
    )
    {
        var identity = account is null
            ? null
            : new ScimAccountIdentity(account.Account, account.Incarnation);

        // WHY: The account of an ended link can be gone from the host, so only a live link asks it for the lock.
        var local = identity is null || link.Detached || link.Deleted
            ? null
            : await mapping
                .Host
                .ReadAsync(_store.Context, scope, mapping.Policy.Target, identity, cancellationToken)
                .ConfigureAwait(false);

        return new ScimAccountLinkState(
            link.Revision,
            link.Detached,
            link.Deleted,
            link.Paused,
            link.Active,
            identity,
            account?.Revision,
            account?.Desired,
            account?.StatusOverride,
            Time(account?.OverrideExpires),
            link.Generation)
        {
            PauseReason = link.PauseReason,
            SourceRevision = link.SourceRevision,
            Ended = Time(link.EndedUtcTicks),
            DesiredOrigin = account?.DesiredOrigin ?? ScimAccountStatusOrigin.Unmanaged,
            DesiredSourceRevision = account?.DesiredSourceRevision,
            DesiredGeneration = account is null or { DesiredOrigin: ScimAccountStatusOrigin.Unmanaged }
                ? null
                : account.DesiredGeneration,
            SecurityLocked = local?.SecurityLocked,
        };

        static DateTimeOffset? Time(
            long? ticks
        ) => ticks is { } value
            ? new DateTimeOffset(value, TimeSpan.Zero)
            : null;
    }

    private Task<TResult> Run<TResult>(
        ScimProvisioningScope scope,
        string target,
        string operation,
        string? user,
        ScimAccountIdentity? identity,
        Func<TContext, ScimAccountMapping<TContext>, string, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        var mapping = _mappings.SingleOrDefault(m => m.Policy.Covers(scope.TenantId) && m.Policy.Target == target)
            ?? throw new InvalidOperationException("The selected account target is unavailable.");

        return _store.RunMutationAsync(
            scope,
            async (session, unitCancellationToken) =>
            {
                session.BeginHostMapping();
                await mapping
                    .Host
                    .AuthorizeAsync(
                        _store.Context,
                        scope,
                        target,
                        operation,
                        user,
                        identity,
                        unitCancellationToken)
                    .ConfigureAwait(false);

                return await action(_store.Context, mapping, session.OperationId, unitCancellationToken)
                    .ConfigureAwait(false);
            },
            user is null
                ? null
                : [mapping.LockKeys(scope, user)],
            cancellationToken);
    }

    private static void Match(
        long expected,
        long actual
    )
    {
        if (expected != actual)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.PreconditionFailed,
                null,
                "The local account projection revision has changed.");
        }
    }
}
