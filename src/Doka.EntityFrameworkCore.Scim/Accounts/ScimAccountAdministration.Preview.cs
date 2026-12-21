namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountAdministration<TContext>
{
    /// <summary>
    ///     Lists a bounded batch of accounts awaiting the configured generation. Each completed account leaves the
    ///     pending inventory.
    /// </summary>
    public Task<IReadOnlyList<ScimAccountIdentity>> PendingGenerationAsync(
        ScimProvisioningScope scope,
        string target,
        int count,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var mapping = _mappings.Single(m => m.Policy.Covers(scope.TenantId) && m.Policy.Target == target);

        return _store.RunObservationAsync<IReadOnlyList<ScimAccountIdentity>>(
            scope,
            async session =>
            {
                session.BeginHostMapping();
                await mapping
                    .Host
                    .AuthorizeAsync(
                        _store.Context,
                        scope,
                        target,
                        "list-pending",
                        null,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                return await _store
                    .Context
                    .Set<ScimAccountRecord>()
                    .AsNoTracking()
                    .Where(account => account.TargetScopeKey == mapping.TargetScopeKey
                        && account.Generation < mapping.Policy.Generation)
                    .OrderBy(account => account.Generation)
                    .ThenBy(account => account.Id)
                    .Take(count)
                    .Select(account => new ScimAccountIdentity(account.Account, account.Incarnation))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken);
    }

    /// <summary>
    ///     Computes expected rights deltas and administrative status from current membership and host state before
    ///     authorizing a generation change.
    /// </summary>
    public Task<ScimAccountTransition> PreviewAsync(
        ScimProvisioningScope scope,
        string target,
        ScimAccountIdentity identity,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(identity);
        var mapping = _mappings.Single(m => m.Policy.Covers(scope.TenantId) && m.Policy.Target == target);

        return _store.RunObservationAsync(
            scope,
            async session =>
            {
                session.BeginHostMapping();
                var db = _store.Context;
                await mapping
                    .Host
                    .AuthorizeAsync(
                        db,
                        scope,
                        target,
                        "preview",
                        null,
                        identity,
                        cancellationToken)
                    .ConfigureAwait(false);

                return await PreviewInTransactionAsync(db, scope, mapping, identity, cancellationToken)
                    .ConfigureAwait(false);
            },
            cancellationToken);
    }

    internal static async Task<ScimAccountTransition> PreviewInTransactionAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountMapping<TContext> mapping,
        ScimAccountIdentity identity,
        CancellationToken cancellationToken
    )
    {
        var account = await ScimAccountMapping<TContext>
            .AccountAsync(db, mapping.AccountId(identity), cancellationToken)
            .ConfigureAwait(false);

        var state = await mapping
            .Host
            .ReadAsync(db, scope, mapping.Policy.Target, identity, cancellationToken)
            .ConfigureAwait(false);

        var links = await db
            .Set<ScimAccountLink>()
            .AsNoTracking()
            .Where(l => l.AccountId == account.Id && !l.Deleted && !l.Detached)
            .OrderBy(l => l.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var participants = links.Where(link => !mapping.Paused(link.Active, link.Paused));
        List<ScimAccountContribution> contributions = [];
        await foreach (var item in mapping
            .MappedMembershipsAsync(db, participants, cancellationToken)
            .ConfigureAwait(false))
        {
            contributions.Add(
                new ScimAccountContribution(
                    item.Link.Source,
                    item.Link.UserId,
                    item.Rule.GroupId,
                    item.Rule.MappingId,
                    item.Rule.Right,
                    item.Link.Revision,
                    mapping.Policy.Generation,
                    item.Direct));
        }

        var rights = mapping.SelectedRights(ScimAccountMapping<TContext>.Ordered(contributions), state);
        var prior = ScimJsonValues
            .Required<string[]>(account.ProviderRights)
            .ToHashSet(StringComparer.Ordinal);

        var desired = account.Desired;
        if (mapping.Policy.AggregateStatus is { } aggregate)
        {
            desired = aggregate(
                links
                    .OrderBy(l => l.Source, StringComparer.Ordinal)
                    .ThenBy(l => l.UserId, StringComparer.Ordinal)
                    .Select(l => new ScimAccountStatusSource(l.Source, l.UserId, l.Active))
                    .ToImmutableArray(),
                account.Desired);
        }
        else if (account.Generation < mapping.Policy.Generation)
        {
            var next = mapping.GenerationStatus(account, links, state);
            desired = next.Handover ?? next.Desired;
        }

        var fields = mapping.Profile is null
            ? []
            : await mapping
                .Profile
                .ComputeAsync(
                    db,
                    scope,
                    account,
                    links,
                    null,
                    null,
                    true,
                    mapping.ManagerAccess,
                    cancellationToken)
                .ConfigureAwait(false);

        return new ScimAccountTransition(
            identity,
            account.Revision,
            account.Generation,
            mapping.Policy.Generation,
            desired,
            state.SecurityLocked,
            account.StatusOverride.HasValue,
            rights
                .Except(prior)
                .Order(StringComparer.Ordinal)
                .ToImmutableArray(),
            prior
                .Except(rights)
                .Order(StringComparer.Ordinal)
                .ToImmutableArray(),
            fields
                .Select(field => field.Destination)
                .ToImmutableArray());
    }
}
