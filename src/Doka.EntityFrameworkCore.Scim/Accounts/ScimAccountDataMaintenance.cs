namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimAccountDataMaintenance<TContext> : IScimAccountDataMaintenance
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly ScimAccountMapping<TContext> _mapping;
    private readonly EfScimStore<TContext> _store;

    public ScimAccountDataMaintenance(
        EfScimStore<TContext> store,
        ScimAccountMapping<TContext> mapping,
        TimeProvider clock
    )
    {
        _store = store;
        _mapping = mapping;
        _clock = clock;
    }

    public async Task<int> PurgeDueAsync(
        int maximumRows,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRows);
        if (_mapping.Policy.Retention is not { } retention)
        {
            return 0;
        }

        var now = _clock.GetUtcNow()
            .UtcTicks;

        // WHY: The due rows are looked up outside a write transaction first, so an idle pass takes no lock.
        var due = Due(retention, now);
        if (!await due
                .Links
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false)
            && !await due
                .Events
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false)
            && !await due
                .Fields
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            return 0;
        }

        const string actor = "scim-account-retention";

        return await _store
            .RunMutationAsync(
                new ScimProvisioningScope(_mapping.Policy.Tenant, actor, actor),
                async (session, unitCancellationToken) =>
                {
                    var removed = await ScimAccountDataRemoval
                        .RemoveAsync(
                            _store.Context,
                            session,
                            due.Links.OrderBy(link => link.EndedUtcTicks),
                            maximumRows,
                            unitCancellationToken)
                        .ConfigureAwait(false);

                    removed += await ScimAccountDataRemoval
                        .RemoveAsync(
                            _store.Context,
                            session,
                            due.Fields.OrderBy(field => field.ReleasedUtcTicks),
                            maximumRows - removed,
                            unitCancellationToken)
                        .ConfigureAwait(false);

                    return removed
                        + await ScimAccountDataRemoval
                            .RemoveAsync(
                                _store.Context,
                                session,
                                due.Events.OrderBy(item => item.UtcTicks),
                                maximumRows - removed,
                                unitCancellationToken)
                            .ConfigureAwait(false);
                },
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Selects the rows whose period has ended. A period that is not set yields a boundary before every stored
    ///     time, so its kind matches nothing.
    /// </summary>
    private (IQueryable<ScimAccountLink> Links, IQueryable<ScimAccountEvent> Events, IQueryable<ScimManagedProfileField>
        Fields) Due(
            ScimAccountRetention retention,
            long now
        )
    {
        var db = _store.Context;
        var collation = ScimSqlCollation.Ordinal(db.Database.ProviderName);

        // WHY: The common suffix makes trailing spaces significant even on padded SQL collations.
        var target = _mapping.Policy.Target + "|";
        var accounts = db
            .Set<ScimAccountRecord>()
            .Where(account => account.TargetScopeKey == _mapping.TargetScopeKey);

        var linksBefore = Boundary(retention.EndedLinks);
        var eventsBefore = Boundary(retention.Events);
        var fieldsBefore = Boundary(retention.ReleasedProfileFields);
        var tenants = _mapping
            .Policy
            .LinkedTenants
            .Add(_mapping.Policy.Tenant)
            .Select(tenant => tenant + "|")
            .ToArray();

        return (db
            .Set<ScimAccountLink>()
            .Where(link => EF.Functions.Collate(link.Target + "|", collation) == target
                && tenants.Contains(EF.Functions.Collate(link.Tenant + "|", collation))
                && link.Deleted
                && link.EndedUtcTicks <= linksBefore), db
            .Set<ScimAccountEvent>()
            .Where(item => item.UtcTicks <= eventsBefore && accounts.Any(account => account.Id == item.AccountId)), db
            .Set<ScimManagedProfileField>()
            .Where(field => !field.Managed
                && field.OverrideJson == null
                && field.ReleasedUtcTicks <= fieldsBefore
                && accounts.Any(account => account.Id == field.AccountId)));

        long Boundary(
            TimeSpan? period
        ) => period is { } age
            ? now - age.Ticks
            : -1;
    }
}
