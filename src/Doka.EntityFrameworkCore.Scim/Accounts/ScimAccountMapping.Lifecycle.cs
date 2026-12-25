namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountMapping<TContext>
{
    internal string TargetScopeKey
        => field ??= ScimIdentityReservation.KeyFor(Policy.Tenant, Policy.Target, "account-projection");

    internal string AccountId(
        ScimAccountIdentity identity
    )
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.Key);
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.Incarnation);

        return ScimAccountRecord.KeyFor(Policy.Tenant, Policy.Target, identity);
    }

    internal async Task AttachAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountLink link,
        ScimAccountIdentity identity,
        string operation,
        ScimResourceSnapshot? incoming,
        bool takeover,
        CancellationToken cancellationToken
    )
    {
        EnsureGeneration(link.Generation, link.PolicyFingerprint);
        var id = AccountId(identity);
        if (Bound(link))
        {
            if (link.AccountId != id)
            {
                throw new InvalidOperationException("The existing account link must first be explicitly detached.");
            }

            return;
        }

        if (link.Deleted)
        {
            throw new InvalidOperationException("A deleted SCIM resource cannot be linked.");
        }

        var state = await Host
            .ReadAsync(db, scope, Policy.Target, identity, cancellationToken)
            .ConfigureAwait(false);

        var (account, added) = await FindOrAddAccountAsync(db, id, identity, state, cancellationToken)
            .ConfigureAwait(false);

        EnsureGeneration(account.Generation, account.PolicyFingerprint);
        await RefuseSecondLinkAsync(db, link, id, cancellationToken)
            .ConfigureAwait(false);

        if (IsLeader(link))
        {
            await RequireSingleLeaderAsync(db, link, account.Id, cancellationToken)
                .ConfigureAwait(false);

            Lead(link, account, state, added, takeover);
        }

        link.Detached = false;
        link.EndedUtcTicks = null;
        link.AccountId = id;
        link.Revision = checked(link.Revision + 1);
        link.LastActor = scope.ActorId;
        link.LastOperation = operation;
        Approve(db, link);
        await RebuildRightsAsync(db, link, cancellationToken)
            .ConfigureAwait(false);

        await ProjectAsync(
                db,
                scope,
                account,
                operation,
                "link",
                false,
                new ScimAccountProjectionOptions(Incoming: incoming),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<(ScimAccountRecord Account, bool Added)> FindOrAddAccountAsync(
        TContext db,
        string id,
        ScimAccountIdentity identity,
        ScimLocalAccount state,
        CancellationToken cancellationToken
    )
    {
        var account = await FindTrackedAsync(db.Set<ScimAccountRecord>(), id, cancellationToken)
            .ConfigureAwait(false);

        if (account is not null)
        {
            return (account, false);
        }

        account = new ScimAccountRecord(
            id: id,
            targetScopeKey: TargetScopeKey,
            tenant: Policy.Tenant,
            target: Policy.Target,
            account: identity.Key,
            incarnation: identity.Incarnation)
        {
            Generation = Policy.Generation,
            PolicyFingerprint = Policy.Fingerprint,
            StatusManaged = Policy.LeadingSource is not null || Policy.AggregateStatus is not null,
        };

        if (Policy.LeadingSource is not null)
        {
            var (desired, origin) = state.NewlyCreated
                ? (Policy.NewAccountActive, ScimAccountStatusOrigin.NewAccountRule)
                : ExistingStatus(state);

            account.Desire(desired, origin, null);
        }

        Add(db, account);

        return (account, true);
    }

    /// <summary>
    ///     Refuses a second live link of one tenant to an account: all channels of a tenant write one SCIM User per
    ///     person, so two users of that tenant on one account would be two records of one person.
    /// </summary>
    private static async Task RefuseSecondLinkAsync(
        TContext db,
        ScimAccountLink link,
        string accountId,
        CancellationToken cancellationToken
    )
    {
        await db
            .Set<ScimAccountLink>()
            .AsTracking()
            .Where(row => row.AccountId == accountId)
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        var other = CurrentByForeignKey(
                db.Set<ScimAccountLink>()
                    .Local,
                nameof(ScimAccountLink.AccountId),
                accountId)
            .FirstOrDefault(row => row.Id != link.Id && row.Tenant == link.Tenant && Bound(row));

        if (other is not null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                ScimErrorKeywords.Uniqueness,
                $"The account is already linked to user '{other.UserId}' of tenant '{other.Tenant}'. A tenant "
                + "links one SCIM User per person to an account; end that link in the same operation to take the "
                + "account over.");
        }
    }

    /// <summary>Refuses an attached leader link while another live link leads the status of the account.</summary>
    private async Task RequireSingleLeaderAsync(
        TContext db,
        ScimAccountLink link,
        string id,
        CancellationToken cancellationToken
    )
    {
        await db
            .Set<ScimAccountLink>()
            .AsTracking()
            .Where(l => l.AccountId == id)
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (db
            .Set<ScimAccountLink>()
            .Local
            .Any(l => l.AccountId == id && l.Id != link.Id && IsLeader(l) && Bound(l)))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The account already has an active status leader. Name one leading tenant when several tenants use "
                + "the same source name.");
        }
    }

    internal async Task DisconnectAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountLink link,
        ScimJournalEntry? deletion,
        string operation,
        CancellationToken cancellationToken
    )
    {
        EnsureGeneration(link.Generation, link.PolicyFingerprint);
        if (link.Deleted
            || (link.Detached && deletion is null))
        {
            return;
        }

        var bound = Bound(link);
        var deleted = deletion is not null;
        link.Detached = !deleted;
        link.Deleted = deleted;
        link.EndedUtcTicks = deletion?.ChangedUtcTicks
            ?? _clock.GetUtcNow()
                .UtcTicks;

        link.LastActor = scope.ActorId;
        link.LastOperation = operation;
        link.Revision = checked(link.Revision + 1);
        Approve(db, link);
        if (!bound)
        {
            return;
        }

        var account = await AccountAsync(db, BoundAccount(link), cancellationToken)
            .ConfigureAwait(false);

        foreach (var right in await RowsAsync(db, link, cancellationToken)
            .ConfigureAwait(false))
        {
            Remove(db, right);
        }

        if (IsLeader(link))
        {
            LoseLeader(account, link);
        }

        await ProjectAsync(
                db,
                scope,
                account,
                operation,
                deleted
                    ? "delete"
                    : "detach",
                deleted,
                new ScimAccountProjectionOptions(Deletion: deletion),
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task RebuildRightsAsync(
        TContext db,
        ScimAccountLink link,
        CancellationToken cancellationToken
    )
    {
        var desired = new Dictionary<string, (ScimGroupRight rule, bool Direct)>(StringComparer.Ordinal);
        await foreach (var item in MappedMembershipsAsync(db, [link], cancellationToken)
            .ConfigureAwait(false))
        {
            desired.Add(RightKey(link.Id, item.Rule), (item.Rule, item.Direct));
        }

        var rows = await RowsAsync(db, link, cancellationToken)
            .ConfigureAwait(false);

        var retained = await RetainedRightsAsync(
                db,
                [link],
                rows.Where(row => !desired.ContainsKey(row.Id)),
                cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in rows)
        {
            if (desired.Remove(row.Id, out var item))
            {
                row.Direct = item.Direct;
                row.Generation = Policy.Generation;
                row.LinkRevision = link.Revision;
                Approve(db, row);
            }
            else if (!retained.Contains(row.Id))
            {
                Remove(db, row);
            }
        }

        foreach (var (id, item) in desired)
        {
            AddRight(db, id, link, item.rule, item.Direct);
        }
    }

    internal static ImmutableArray<ScimAccountContribution> Ordered(
        IEnumerable<ScimAccountContribution> values
    ) => values
        .OrderBy(x => x.Source, StringComparer.Ordinal)
        .ThenBy(x => x.UserId, StringComparer.Ordinal)
        .ThenBy(x => x.GroupId, StringComparer.Ordinal)
        .ThenBy(x => x.MappingId, StringComparer.Ordinal)
        .ThenBy(x => x.Right, StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToImmutableArray();

    internal HashSet<string> SelectedRights(
        ImmutableArray<ScimAccountContribution> contributions,
        ScimLocalAccount state
    )
    {
        var supported = contributions
            .Select(c => c.Right)
            .ToHashSet(StringComparer.Ordinal);

        var selected = Policy
                .AggregateRights
                ?.Invoke(contributions)
                .ToHashSet(StringComparer.Ordinal)
            ?? supported;

        if (!selected.IsSubsetOf(supported))
        {
            throw new InvalidOperationException("An aggregation policy selected an unsupported SCIM right.");
        }

        if (state.SuppressAllProviderRights)
        {
            selected.Clear();
        }
        else if (state.SuppressProviderRights is { } hidden)
        {
            selected.ExceptWith(hidden);
        }

        return selected;
    }
}
