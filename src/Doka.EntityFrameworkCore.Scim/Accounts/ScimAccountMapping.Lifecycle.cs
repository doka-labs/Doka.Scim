namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountMapping<TContext>
{
    internal string TargetScopeKey
        => ScimIdentityReservation.KeyFor(Policy.Tenant, Policy.Target, "account-projection");

    internal string AccountId(
        ScimAccountIdentity identity
    )
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.Key);
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.Incarnation);

        return ScimIdentityReservation.KeyFor(
            Policy.Tenant,
            Policy.Target,
            ScimIdentityReservation.KeyFor(identity.Key, identity.Incarnation, ""));
    }

    internal async Task AttachAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountLink link,
        ScimAccountIdentity identity,
        string operation,
        ScimResourceSnapshot? incoming,
        CancellationToken cancellationToken
    )
    {
        EnsureGeneration(link.Generation);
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

        var account = await FindOrAddAccountAsync(db, id, identity, state, cancellationToken)
            .ConfigureAwait(false);

        EnsureGeneration(account.Generation);
        await RefuseSecondLinkAsync(db, link, id, cancellationToken)
            .ConfigureAwait(false);

        if (IsLeader(link))
        {
            await LeadAsync(db, link, account, state, cancellationToken)
                .ConfigureAwait(false);
        }

        link.Detached = false;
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

    private async Task<ScimAccountRecord> FindOrAddAccountAsync(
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
            return account;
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
            StatusManaged = Policy.LeadingSource is not null || Policy.AggregateStatus is not null,
            Desired = Policy.LeadingSource switch
            {
                null => null,
                _ when state.NewlyCreated => Policy.NewAccountActive,
                _ => Policy.ExistingAccountActive ?? state.AdministrativeActive,
            },
        };

        Add(db, account);

        return account;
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
                null,
                $"The account is already linked to user '{other.UserId}' of tenant '{other.Tenant}'. A tenant "
                + "links one SCIM User per person to an account; end that link in the same operation to take the "
                + "account over.");
        }
    }

    /// <summary>Makes the attached leader link the account's only active status leader and takes its desired
    /// status.</summary>
    private async Task LeadAsync(
        TContext db,
        ScimAccountLink link,
        ScimAccountRecord account,
        ScimLocalAccount state,
        CancellationToken cancellationToken
    )
    {
        var id = account.Id;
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
            throw new InvalidOperationException("The account already has an active status leader.");
        }

        account.Desired = link.Active
            ?? (state.NewlyCreated
                ? Policy.NewAccountActive
                : Policy.ExistingAccountActive ?? state.AdministrativeActive);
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
        EnsureGeneration(link.Generation);
        if (link.Deleted
            || (link.Detached && deletion is null))
        {
            return;
        }

        var bound = Bound(link);
        var deleted = deletion is not null;
        link.Detached = !deleted;
        link.Deleted = deleted;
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
            account.Desired = Policy.LostLeaderStatus ?? account.Desired;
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

        foreach (var row in await RowsAsync(db, link, cancellationToken)
            .ConfigureAwait(false))
        {
            if (desired.Remove(row.Id, out var item))
            {
                row.Direct = item.Direct;
                row.Generation = Policy.Generation;
                row.LinkRevision = link.Revision;
                Approve(db, row);
            }
            else
            {
                Remove(db, row);
            }
        }

        foreach (var (id, item) in desired)
        {
            AddRight(db, id, link, item.rule, item.Direct);
        }
    }

    internal (bool? Desired, bool? Handover, bool Managed) GenerationStatus(
        ScimAccountRecord account,
        List<ScimAccountLink> links,
        ScimLocalAccount state
    )
    {
        if (Policy.AggregateStatus is not null)
        {
            return (account.Desired, null, true);
        }

        if (Policy.LeadingSource is null)
        {
            if (!account.StatusManaged)
            {
                return (null, null, false);
            }

            var handover = Policy.HandoverStatus is { } decide
                ? decide(account.Desired, state)
                : account.Desired;

            if (Policy.HandoverStatus is null
                && handover is null)
            {
                throw new InvalidOperationException(
                    "The released status mapping has no proven administrative baseline.");
            }

            return (null, handover, false);
        }

        var leader = links.SingleOrDefault(l => Bound(l) && l.Source == Policy.LeadingSource);
        var desired = leader is null
            ? Policy.LostLeaderStatus ?? account.Desired
            : leader.Active ?? account.Desired ?? Policy.ExistingAccountActive ?? state.AdministrativeActive;

        return (desired, null, true);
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
