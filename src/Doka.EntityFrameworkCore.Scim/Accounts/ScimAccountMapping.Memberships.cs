namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimAccountMapping<TContext>
{
    private async Task StageMembershipBatchAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimMembershipReachabilityChange[] batch,
        HashSet<string> changed,
        CancellationToken cancellationToken
    )
    {
        var links = db.Set<ScimAccountLink>();
        var trackedLinks = links.Local;
        var subjects = batch
            .Select(delta => delta.Membership.SubjectId)
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(
                user => user,
                user => LockKeys(scope, user)
                    .Link,
                StringComparer.Ordinal);

        var missing = subjects
            .Values
            .Where(id => trackedLinks.FindEntry(id) is null)
            .ToArray();

        if (missing.Length != 0)
        {
            await links
                .AsTracking()
                .Where(link => missing.Contains(link.Id))
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var bound = new Dictionary<string, ScimAccountLink>(StringComparer.Ordinal);
        foreach (var (subject, id) in subjects)
        {
            if (trackedLinks.FindEntry(id)
                    ?.Entity is not { } link
                || !Bound(link))
            {
                continue;
            }

            EnsureGeneration(link.Generation, link.PolicyFingerprint);
            bound.Add(subject, link);
        }

        if (bound.Count == 0)
        {
            return;
        }

        var ids = bound
            .Values
            .Select(link => link.Id)
            .ToHashSet(StringComparer.Ordinal);

        var groups = batch
            .Select(delta => delta.Membership.GroupId)
            .ToHashSet(StringComparer.Ordinal);

        var rights = db.Set<ScimAccountRight>();
        await rights
            .AsTracking()
            .Where(row => ids.Contains(row.LinkId) && groups.Contains(row.GroupId))
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        var localRights = rights.Local;
        var existing = ids
            .SelectMany(id => CurrentByForeignKey(localRights, nameof(ScimAccountRight.LinkId), id))
            .Where(row => groups.Contains(row.GroupId))
            .ToLookup(row => (row.LinkId, row.GroupId));

        ReconcileRights(db, batch, bound, existing, changed);
    }

    /// <summary>Adds, updates and removes the rights of bound links so they match the changed group
    /// memberships.</summary>
    private void ReconcileRights(
        TContext db,
        ScimMembershipReachabilityChange[] batch,
        Dictionary<string, ScimAccountLink> bound,
        ILookup<(string LinkId, string GroupId), ScimAccountRight> existing,
        HashSet<string> changed
    )
    {
        var wanted = new Dictionary<string, ScimGroupRight>(StringComparer.Ordinal);
        foreach (var delta in batch)
        {
            if (!bound.TryGetValue(delta.Membership.SubjectId, out var link))
            {
                continue;
            }

            wanted.Clear();
            foreach (var rule in _groupRights.Matching(
                link.Tenant,
                link.Source,
                delta.Membership.GroupId,
                delta.IsDirect))
            {
                wanted.Add(RightKey(link.Id, rule), rule);
            }

            foreach (var row in existing[(link.Id, delta.Membership.GroupId)])
            {
                if (wanted.Remove(row.Id)
                    || Keeps(row, delta))
                {
                    // WHY: A rule matches only a membership with a known origin, so a kept row has one.
                    if (delta.IsDirect is not { } direct
                        || row.Direct == direct)
                    {
                        continue;
                    }

                    row.Direct = direct;
                    Approve(db, row);
                }
                else
                {
                    Remove(db, row);
                }

                changed.Add(BoundAccount(link));
            }

            if (delta.IsDirect is not { } added)
            {
                continue;
            }

            foreach (var (id, rule) in wanted)
            {
                AddRight(db, id, link, rule, added);
                changed.Add(BoundAccount(link));
            }
        }
    }

    /// <summary>
    ///     Gets whether a contribution of an earlier generation stays although no current rule grants it: the policy
    ///     keeps withdrawn rights, and the user is still a member of the group.
    /// </summary>
    private bool Keeps(
        ScimAccountRight row,
        ScimMembershipReachabilityChange delta
    ) => Policy.WithdrawnRights == ScimWithdrawnRightsRule.Keep
        && row.Generation < Policy.Generation
        && delta.IsDirect is not null;

    /// <summary>
    ///     Returns the contributions of earlier generations that stay although no current rule grants them. Each
    ///     keeps its old generation, which names its origin.
    /// </summary>
    internal async Task<HashSet<string>> RetainedRightsAsync(
        TContext db,
        IReadOnlyCollection<ScimAccountLink> links,
        IEnumerable<ScimAccountRight> unmatched,
        CancellationToken cancellationToken
    )
    {
        var retained = new HashSet<string>(StringComparer.Ordinal);
        if (Policy.WithdrawnRights != ScimWithdrawnRightsRule.Keep)
        {
            return retained;
        }

        var owners = links.ToDictionary(link => link.Id, StringComparer.Ordinal);
        foreach (var rows in unmatched
            .Where(row => row.Generation < Policy.Generation)
            .GroupBy(row => row.LinkId, StringComparer.Ordinal))
        {
            var link = owners[rows.Key];
            var inventory = ScimIdentityReservation.KeyFor(link.Tenant, link.Source, string.Empty);
            var groups = rows.ToLookup(
                row => ScimIdentityReservation.KeyFor(link.Tenant, link.Source, row.GroupId),
                row => row.Id,
                StringComparer.Ordinal);

            foreach (var keys in groups
                .Select(group => group.Key)
                .Chunk(128))
            {
                var joined = await db
                    .Set<ScimGroupAffiliationRecord>()
                    .AsNoTracking()
                    .Where(row => row.InventoryDigest == inventory
                        && row.MemberKey == link.SubjectKey
                        && keys.Contains(row.GroupKey))
                    .Select(row => row.GroupKey)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                retained.UnionWith(joined.SelectMany(key => groups[key]));
            }
        }

        return retained;
    }

    internal async IAsyncEnumerable<(ScimAccountLink Link, ScimGroupRight Rule, bool Direct)> MappedMembershipsAsync(
        TContext db,
        IEnumerable<ScimAccountLink> links,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        foreach (var inventory in links.GroupBy(link => (link.Tenant, link.Source)))
        {
            var (tenant, source) = inventory.Key;
            if (!Policy.Covers(tenant))
            {
                throw new InvalidOperationException("Account link belongs to a tenant outside the account policy.");
            }

            if (!_groupRights.Sources.TryGetValue((tenant, source), out var groups))
            {
                continue;
            }

            var digest = groups.InventoryDigest;
            var subjects = inventory.ToDictionary(link => link.SubjectKey, StringComparer.Ordinal);
            foreach (var members in subjects.Keys.Chunk(128))
            {
                foreach (var parents in groups.StorageKeyBatches)
                {
                    var memberships = db
                        .Set<ScimGroupAffiliationRecord>()
                        .AsNoTracking()
                        .Where(row => row.InventoryDigest == digest
                            && members.Contains(row.MemberKey)
                            && parents.Contains(row.GroupKey))
                        .Select(row => new
                        {
                            row.MemberKey,
                            row.GroupKey,
                            row.Direct,
                        });

                    await foreach (var row in memberships
                        .AsAsyncEnumerable()
                        .WithCancellation(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        foreach (var rule in groups.ByStorageKey[row.GroupKey])
                        {
                            if (row.Direct
                                || rule.IncludeIndirect)
                            {
                                yield return (subjects[row.MemberKey], rule, row.Direct);
                            }
                        }
                    }
                }
            }
        }
    }
}
