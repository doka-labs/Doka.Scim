namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimAccountOverrideMaintenance<TContext> : IScimAccountOverrideMaintenance
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly ScimAccountMapping<TContext> _mapping;
    private readonly EfScimStore<TContext> _store;

    public ScimAccountOverrideMaintenance(
        EfScimStore<TContext> store,
        ScimAccountMapping<TContext> mapping,
        TimeProvider clock
    )
    {
        _store = store;
        _mapping = mapping;
        _clock = clock;
    }

    public async Task<int> ExpireDueAsync(
        int maximumAccounts,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumAccounts);
        var now = _clock.GetUtcNow()
            .UtcTicks;

        var due = await _store
            .Context
            .Set<ScimAccountRecord>()
            .AsNoTracking()
            .Where(row => row.TargetScopeKey == _mapping.TargetScopeKey
                && row.Generation == _mapping.Policy.Generation
                && row.OverrideExpires <= now)
            .OrderBy(row => row.OverrideExpires)
            .ThenBy(row => row.Id)
            .Take(maximumAccounts)
            .Select(row => new
            {
                row.Id,
                row.OverrideSource,
                row.OverrideTenant,
                row.Revision,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var applied = 0;
        foreach (var item in due)
        {
            if (item is not { OverrideSource: { } source, OverrideTenant: { } tenant })
            {
                throw new InvalidOperationException("The expiring override has no trusted source context.");
            }

            // WHY: The override can come from a linked tenant; its expiry runs in the inventory that set it.
            var scope = new ScimProvisioningScope(tenant, source, "scim-override-expiry");
            var completed = await _store
                .RunMutationAsync(
                    scope,
                    async (session, unitCancellationToken) =>
                    {
                        var account = await ScimAccountMapping<TContext>
                            .AccountAsync(_store.Context, item.Id, unitCancellationToken)
                            .ConfigureAwait(false);

                        if (account.Generation != _mapping.Policy.Generation
                            || account.Revision != item.Revision
                            || account.OverrideExpires is null
                            || account.OverrideExpires
                            > _clock.GetUtcNow()
                                .UtcTicks
                            || account.OverrideSource != source
                            || account.OverrideTenant != tenant)
                        {
                            return false;
                        }

                        session.BeginHostMapping();
                        await _mapping
                            .ProjectAsync(
                                _store.Context,
                                scope,
                                account,
                                session.OperationId,
                                "override-expiry",
                                false,
                                unitCancellationToken)
                            .ConfigureAwait(false);

                        return true;
                    },
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            if (completed)
            {
                applied++;
            }
        }

        return applied;
    }
}
