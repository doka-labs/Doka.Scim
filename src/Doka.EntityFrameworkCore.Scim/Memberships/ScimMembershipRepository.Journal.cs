namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimMembershipRepository
{
    private static JsonElement DisplayView(
        string? display
    )
    {
        var membership = new JsonObject();
        if (display is not null)
        {
            membership[ScimAttributeNames.Display] = display;
        }

        return JsonSerializer.SerializeToElement(
            new JsonObject { [ScimAttributeNames.Groups] = new JsonArray(membership) });
    }

    private static async IAsyncEnumerable<(string Key, JsonObject? View)> ReadDependentViewsAsync(
        DbContext db,
        ScimProvisioningScope scope,
        string inventory,
        (string Key, string? Display)? renamedOwner,
        HashSet<string> changedViews,
        Dictionary<string, (int Start, int Count)>.KeyCollection? topologyChangedMembers,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        IEnumerable<string> priorGroupKeys = changedViews;
        if (topologyChangedMembers is not null)
        {
            foreach (var key in changedViews)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!topologyChangedMembers.Contains(key))
                {
                    yield return (key, null);
                }
            }

            priorGroupKeys = topologyChangedMembers;
        }

        foreach (var keys in priorGroupKeys.Chunk(128))
        {
            var views = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            var links = from link in db
                    .Set<ScimGroupAffiliationRecord>()
                    .AsNoTracking()
                join parent in db.Set<ScimResourceRecord>() on link.GroupKey equals parent.StorageKey
                where link.InventoryDigest == inventory && keys.Contains(link.MemberKey)
                orderby parent.StorageKey
                select new
                {
                    link.MemberKey,
                    link.GroupKey,
                    parent.Id,
                    parent.DisplayName,
                    parent.ResourceEndpoint,
                    link.Direct,
                };

            await foreach (var link in links
                .TagWith("SCIM membership journal prior groups")
                .AsAsyncEnumerable()
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                // WHY: The renamed owner was saved before its dependents are journaled; their previous view shows
                // its previous name.
                var display = renamedOwner is { } owner && owner.Key == link.GroupKey
                    ? owner.Display
                    : link.DisplayName;

                AddPreviousValue(
                    views,
                    link.MemberKey,
                    ScimAttributeNames.Groups,
                    GroupItem(scope, link.ResourceEndpoint, link.Id, display, link.Direct));
            }

            foreach (var key in keys)
            {
                yield return (key, views.GetValueOrDefault(key) ?? []);
            }
        }
    }

    private static void AddPreviousValue(
        Dictionary<string, JsonObject> views,
        string key,
        string property,
        JsonObject item
    )
    {
        if (!views.TryGetValue(key, out var fields))
        {
            views.Add(key, fields = []);
        }

        if (fields[property] is not JsonArray items)
        {
            fields[property] = items = [];
        }

        items.Add(item);
    }

    private static (string Paths, string? Values) CaptureDependent(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        ScimResourceRecord owner,
        ScimJournalPolicy policy,
        ReadOnlySpan<(string Group, string Member, bool? WasDirect, bool? IsDirect)> deltas,
        Dictionary<string, ScimResourceRecord> resources,
        bool renamed,
        JsonObject view
    )
    {
        var type = ScimMembershipReference.Definition(scope, resource);
        var parentMembers = ScimMembershipTarget.FieldForSchema(resource.BaseSchemaId) == ScimAttributeNames.Members;
        if (parentMembers)
        {
            view.Remove(ScimAttributeNames.Groups);
        }

        var before = JsonSerializer.SerializeToElement(view);
        if (parentMembers)
        {
            RemoveOwnerMember(scope, owner, before, view);
        }
        else if (renamed && deltas.IsEmpty)
        {
            RenameOwnerGroup(owner, view);
        }
        else
        {
            ApplyGroupDeltas(scope, owner, deltas, resources, renamed, view);
        }

        return ScimJournalCapture.Read(scope, type, policy, before, JsonSerializer.SerializeToElement(view), []);
    }

    /// <summary>Removes the deleted owner from the member list of a parent group view.</summary>
    private static void RemoveOwnerMember(
        ScimProvisioningScope scope,
        ScimResourceRecord owner,
        JsonElement before,
        JsonObject view
    )
    {
        var members = view
            .RequiredMember(ScimAttributeNames.Members)
            .AsArray();

        var index = 0;
        foreach (var member in before
            .GetProperty(ScimAttributeNames.Members)
            .EnumerateArray())
        {
            if (ScimMembershipReference.MemberId(scope, member) == owner.Id)
            {
                members.RemoveAt(index);
                break;
            }

            index++;
        }

        if (members.Count == 0)
        {
            view.Remove(ScimAttributeNames.Members);
        }
    }

    /// <summary>Updates the display name of the renamed owner in a member's group view.</summary>
    private static void RenameOwnerGroup(
        ScimResourceRecord owner,
        JsonObject view
    )
    {
        if (view[ScimAttributeNames.Groups] is not JsonArray prior)
        {
            return;
        }

        foreach (var group in prior.Select(ScimJsonValues.Item))
        {
            if (group
                    .RequiredMember(ScimAttributeNames.Value)
                    .GetValue<string>()
                != owner.Id)
            {
                continue;
            }

            group[ScimAttributeNames.Display] = owner.DisplayName;
            break;
        }
    }

    /// <summary>Applies the affiliation deltas of a member to its group view, ordered by group key.</summary>
    private static void ApplyGroupDeltas(
        ScimProvisioningScope scope,
        ScimResourceRecord owner,
        ReadOnlySpan<(string Group, string Member, bool? WasDirect, bool? IsDirect)> deltas,
        Dictionary<string, ScimResourceRecord> resources,
        bool renamed,
        JsonObject view
    )
    {
        var groups = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
        if (view[ScimAttributeNames.Groups] is JsonArray prior)
        {
            foreach (var node in prior)
            {
                var item = ScimJsonValues.Item(node);
                var key = ScimIdentityReservation.KeyFor(
                    scope.TenantId,
                    scope.SourceId,
                    item
                        .RequiredMember(ScimAttributeNames.Value)
                        .GetValue<string>());

                if (renamed && key == owner.StorageKey)
                {
                    item[ScimAttributeNames.Display] = owner.DisplayName;
                }

                groups.Add(key, item);
            }

            prior.Clear();
        }

        foreach (var delta in deltas)
        {
            if (delta.IsDirect is { } direct)
            {
                var group = resources[delta.Group];
                groups[delta.Group] = GroupItem(scope, group.ResourceEndpoint, group.Id, group.DisplayName, direct);
            }
            else
            {
                groups.Remove(delta.Group);
            }
        }

        if (groups.Count == 0)
        {
            view.Remove(ScimAttributeNames.Groups);
            return;
        }

        var items = view[ScimAttributeNames.Groups] as JsonArray ?? [];
        foreach (var item in groups.Values)
        {
            items.Add(item);
        }

        view[ScimAttributeNames.Groups] = items;
    }
}
