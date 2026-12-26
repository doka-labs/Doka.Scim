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
            async (session, unitCancellationToken) =>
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
                        unitCancellationToken)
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
                    .ToListAsync(unitCancellationToken)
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
            async (session, unitCancellationToken) =>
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
                        unitCancellationToken)
                    .ConfigureAwait(false);

                return await PreviewInTransactionAsync(db, scope, mapping, identity, unitCancellationToken)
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

        if (account.Generation == mapping.Policy.Generation)
        {
            mapping.EnsureRules(account.PolicyFingerprint);
        }

        var participants = links
            .Where(link => mapping.PauseReason(link.Active, link.PauseReason) == ScimAccountPauseReason.None)
            .ToArray();

        List<ScimAccountContribution> contributions = [];
        var granted = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var item in mapping
            .MappedMembershipsAsync(db, participants, cancellationToken)
            .ConfigureAwait(false))
        {
            granted.Add(ScimAccountMapping<TContext>.RightKey(item.Link.Id, item.Rule));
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

        contributions.AddRange(
            await RetainedContributionsAsync(db, mapping, participants, granted, cancellationToken)
                .ConfigureAwait(false));

        var rights = mapping.SelectedRights(ScimAccountMapping<TContext>.Ordered(contributions), state);
        var prior = ScimJsonValues
            .Required<string[]>(account.ProviderRights)
            .ToHashSet(StringComparer.Ordinal);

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
                    DateTimeOffset.MinValue,
                    mapping.ManagerAccess,
                    cancellationToken)
                .ConfigureAwait(false);

        return new ScimAccountTransition(
            identity,
            account.Revision,
            account.Generation,
            mapping.Policy.Generation,
            ProposedStatus(mapping, account, links, state),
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

    /// <summary>Returns the desired status the account takes when it is reconciled now.</summary>
    private static bool? ProposedStatus(
        ScimAccountMapping<TContext> mapping,
        ScimAccountRecord account,
        List<ScimAccountLink> links,
        ScimLocalAccount state
    )
    {
        if (mapping.Policy.AggregateStatus is { } aggregate)
        {
            return aggregate(
                links
                    .OrderBy(l => l.Source, StringComparer.Ordinal)
                    .ThenBy(l => l.UserId, StringComparer.Ordinal)
                    .Select(l => new ScimAccountStatusSource(l.Source, l.UserId, l.Active))
                    .ToImmutableArray(),
                account.Desired);
        }

        if (account.Generation == mapping.Policy.Generation)
        {
            return account.Desired;
        }

        var next = mapping.GenerationStatus(account, links, state);

        return next.Handover ?? next.Desired;
    }

    /// <summary>Returns the contributions that stay although no rule of the previewed generation grants
    /// them.</summary>
    private static async Task<ScimAccountContribution[]> RetainedContributionsAsync(
        TContext db,
        ScimAccountMapping<TContext> mapping,
        ScimAccountLink[] links,
        HashSet<string> granted,
        CancellationToken cancellationToken
    )
    {
        if (mapping.Policy.WithdrawnRights != ScimWithdrawnRightsRule.Keep)
        {
            return [];
        }

        var ids = links
            .Select(link => link.Id)
            .ToArray();

        var rows = await db
            .Set<ScimAccountRight>()
            .AsNoTracking()
            .Where(row => ids.Contains(row.LinkId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var retained = await mapping
            .RetainedRightsAsync(db, links, rows.Where(row => !granted.Contains(row.Id)), cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Where(row => retained.Contains(row.Id))
            .Join(
                links,
                row => row.LinkId,
                link => link.Id,
                (row, link) => new ScimAccountContribution(
                    link.Source,
                    link.UserId,
                    row.GroupId,
                    row.MappingId,
                    row.Right,
                    row.LinkRevision,
                    row.Generation,
                    row.Direct),
                StringComparer.Ordinal)
            .ToArray();
    }
}
