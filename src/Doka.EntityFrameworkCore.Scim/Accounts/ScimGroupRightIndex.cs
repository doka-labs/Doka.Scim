namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimGroupRightIndex
{
    internal ScimGroupRightIndex(
        ScimAccountPolicy policy
    )
    {
        ArgumentNullException.ThrowIfNull(policy);
        Sources = policy
            .Rights
            .GroupBy(rule => (Tenant: policy.TenantOf(rule), rule.Source))
            .ToDictionary(group => group.Key, group => new SourceRules(group.Key.Tenant, group.Key.Source, group));
    }

    internal IReadOnlyDictionary<(string Tenant, string Source), SourceRules> Sources { get; }

    internal IEnumerable<ScimGroupRight> Matching(
        string tenant,
        string source,
        string group,
        bool? direct
    )
    {
        if (direct is null
            || !Sources.TryGetValue((tenant, source), out var rules))
        {
            return [];
        }

        var matches = rules.ByGroupId[group];

        return direct.Value
            ? matches
            : matches.Where(rule => rule.IncludeIndirect);
    }

    internal sealed class SourceRules
    {
        internal SourceRules(
            string tenant,
            string source,
            IEnumerable<ScimGroupRight> rules
        )
        {
            InventoryDigest = ScimIdentityReservation.KeyFor(tenant, source, string.Empty);
            ByGroupId = rules.ToLookup(rule => rule.GroupId, StringComparer.Ordinal);
            ByStorageKey = ByGroupId.ToDictionary(
                group => ScimIdentityReservation.KeyFor(tenant, source, group.Key),
                group => group,
                StringComparer.Ordinal);

            StorageKeyBatches = ByStorageKey
                .Keys
                .Chunk(128)
                .ToArray();
        }

        internal string InventoryDigest { get; }
        internal ILookup<string, ScimGroupRight> ByGroupId { get; }
        internal IReadOnlyDictionary<string, IGrouping<string, ScimGroupRight>> ByStorageKey { get; }
        internal IReadOnlyList<string[]> StorageKeyBatches { get; }
    }
}
