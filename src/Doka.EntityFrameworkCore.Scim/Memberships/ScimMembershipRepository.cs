namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimMembershipRepository
{
    /// <summary>Marks the reads that load the resources of a membership write.</summary>
    internal const string ResourceBatchTag = "SCIM membership resources";

    internal static IQueryable<ScimGroupMemberRecord> ExistingEdges(
        IQueryable<ScimGroupMemberRecord> inventoryEdges,
        string ownerKey,
        bool deleting
    ) => inventoryEdges.Where(edge => edge.GroupKey == ownerKey || (deleting && edge.MemberKey == ownerKey));

    internal static Task<ScimMembershipChangeSet> StageAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceRecord owner,
        ScimResourceTypeDefinition ownerType,
        JsonElement before,
        JsonElement after,
        ScimCreateSession session,
        string operationId,
        long changedUtcTicks,
        bool patch,
        ScimJournalPolicy journalPolicy,
        ScimJournalProtection journalProtection,
        Dictionary<string, ScimResourceRecord>? membershipTargets,
        bool includeDirectChanges,
        bool includeDerivedChanges,
        CancellationToken cancellationToken
    ) => new Staging(
        db,
        scope,
        owner,
        ownerType,
        before,
        after,
        session,
        operationId,
        changedUtcTicks,
        patch,
        journalPolicy,
        journalProtection,
        membershipTargets,
        includeDirectChanges,
        includeDerivedChanges).StageAsync(cancellationToken);

    private static bool Conflicts(
        string? old,
        string? provided
    ) => old is not null
        && provided is not null
        && old != provided
        && ScimStringComparison.GetKey(old, false) != ScimStringComparison.GetKey(provided, false);

    internal static async Task ValidateTargetsAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceRecord owner,
        ScimResourceTypeDefinition type,
        Dictionary<string, ScimGroupMemberRecord> desired,
        Dictionary<string, ScimResourceRecord> targets,
        CancellationToken cancellationToken
    )
    {
        await LoadResourcesAsync(db, owner, desired.Keys, targets, cancellationToken)
            .ConfigureAwait(false);

        foreach (var edge in desired.Values)
        {
            ScimMembershipReference.Validate(
                scope,
                type,
                edge,
                targets.GetValueOrDefault(edge.MemberKey) ?? throw ScimMembershipReference.Invalid());
        }
    }

    private static async Task LoadResourcesAsync(
        DbContext db,
        ScimResourceRecord owner,
        IEnumerable<string> keys,
        Dictionary<string, ScimResourceRecord> resources,
        CancellationToken cancellationToken
    )
    {
        resources.TryAdd(owner.StorageKey, owner);
        var pending = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (resources.ContainsKey(key)
                || !pending.Add(key)
                || pending.Count < 128)
            {
                continue;
            }

            await LoadBatchAsync(cancellationToken)
                .ConfigureAwait(false);

            pending.Clear();
        }

        if (pending.Count != 0)
        {
            await LoadBatchAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        async Task LoadBatchAsync(
            CancellationToken batchCancellationToken
        )
        {
            var batch = pending.ToArray();
            var rows = db
                .Set<ScimResourceRecord>()
                .AsTracking()
                .TagWith(ResourceBatchTag)
                .Where(r => r.InventoryDigest == owner.InventoryDigest && batch.Contains(r.StorageKey));

            await foreach (var row in rows
                .AsAsyncEnumerable()
                .WithCancellation(batchCancellationToken)
                .ConfigureAwait(false))
            {
                resources.Add(row.StorageKey, row);
            }
        }
    }

    internal static async Task ReadAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceRecord owner,
        JsonObject body,
        CancellationToken cancellationToken
    )
    {
        if (scope.TenantId != owner.TenantId
            || scope.SourceId != owner.SourceId)
        {
            throw new InvalidOperationException("The resource belongs to another SCIM inventory.");
        }

        var field = ScimMembershipTarget.FieldForSchema(owner.BaseSchemaId);
        if (field is null)
        {
            return;
        }

        var values = new JsonArray();
        if (field == ScimAttributeNames.Members)
        {
            var edges = MemberValues(
                db
                    .Set<ScimGroupMemberRecord>()
                    .Where(row => row.InventoryDigest == owner.InventoryDigest && row.GroupKey == owner.StorageKey));

            await foreach (var edge in edges
                .AsAsyncEnumerable()
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                values.Add(MemberItem(edge));
            }

            if (values.Count > 0)
            {
                body[ScimAttributeNames.Members] = values;
            }
        }
        else
        {
            var query = from link in db
                    .Set<ScimGroupAffiliationRecord>()
                    .AsNoTracking()
                join parent in db.Set<ScimResourceRecord>() on link.GroupKey equals parent.StorageKey
                where link.InventoryDigest == owner.InventoryDigest && link.MemberKey == owner.StorageKey
                orderby parent.StorageKey
                select new
                {
                    parent.Id,
                    parent.DisplayName,
                    parent.ResourceEndpoint,
                    link.Direct,
                };

            await foreach (var group in query
                .AsAsyncEnumerable()
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                values.Add(GroupItem(scope, group.ResourceEndpoint, group.Id, group.DisplayName, group.Direct));
            }

            if (values.Count > 0)
            {
                body[ScimAttributeNames.Groups] = values;
            }
        }
    }

    private static IQueryable<MemberValue> MemberValues(
        IQueryable<ScimGroupMemberRecord> edges
    ) => edges
        .OrderBy(row => row.GroupKey)
        .ThenBy(row => row.Position)
        .Select(row => new MemberValue(row.GroupKey, row.Value, row.Type, row.Display, row.Reference));

    private static JsonObject MemberItem(
        MemberValue edge
    )
    {
        var item = new JsonObject();
        if (edge.Value is not null)
        {
            item[ScimAttributeNames.Value] = edge.Value;
        }

        if (edge.Type is not null)
        {
            item[ScimAttributeNames.Type] = edge.Type;
        }

        if (edge.Display is not null)
        {
            item[ScimAttributeNames.Display] = edge.Display;
        }

        if (edge.Reference is not null)
        {
            item[ScimAttributeNames.Ref] = edge.Reference;
        }

        return item;
    }

    private static JsonObject GroupItem(
        ScimProvisioningScope scope,
        string endpoint,
        string id,
        string? display,
        bool direct
    )
    {
        var path = endpoint.Trim('/') + "/" + Uri.EscapeDataString(id);
        var item = new JsonObject
        {
            [ScimAttributeNames.Value] = id,
            [ScimAttributeNames.Type] = direct
                ? ScimCanonicalValues.Direct
                : ScimCanonicalValues.Indirect,
            [ScimAttributeNames.Ref] = scope.ServiceBase is { } root
                ? root.AbsoluteUri.TrimEnd('/') + "/" + path
                : path,
        };

        if (display is not null)
        {
            item[ScimAttributeNames.Display] = display;
        }

        return item;
    }

    private sealed record MemberValue(
        string GroupKey,
        string? Value,
        string? Type,
        string? Display,
        string? Reference
    );
}
