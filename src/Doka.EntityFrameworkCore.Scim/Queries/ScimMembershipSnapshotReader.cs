namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimMembershipSnapshotReader
{
    internal static async Task ReadAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        Func<string, string, bool> canReadField,
        string[] keys,
        Dictionary<string, JsonObject> bodies,
        CancellationToken cancellationToken
    )
    {
        var field = ScimMembershipTarget.FieldForSchema(type.BaseSchema.Id);
        if (field is null
            || !canReadField(type.BaseSchema.Id, field))
        {
            return;
        }

        var leaves = new Leaves(
            canReadField(type.BaseSchema.Id, field + ".value"),
            canReadField(type.BaseSchema.Id, field + ".display"),
            canReadField(type.BaseSchema.Id, field + ".type"),
            canReadField(type.BaseSchema.Id, field + ".$ref"));

        if (!leaves.Any)
        {
            return;
        }

        var digest = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);
        var related = ScimMembershipSearchQuery.RelatedKeys(scope);
        if (related is { Length: 0 })
        {
            return;
        }

        if (field == ScimAttributeNames.Members)
        {
            await foreach (var row in MemberRows(db, digest, keys, related, leaves)
                .AsAsyncEnumerable()
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                Append(
                    bodies,
                    field,
                    row.Key,
                    row.Value,
                    row.Display,
                    row.Type,
                    row.Reference);
            }

            return;
        }

        await foreach (var row in GroupRows(db, digest, keys, related, leaves)
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            Append(
                bodies,
                field,
                row.Key,
                leaves.Value
                    ? row.Id
                    : null,
                row.Display,
                GroupType(row, leaves),
                GroupAddress(row, leaves, scope));
        }
    }

    private static IQueryable<MembershipItem> MemberRows(
        DbContext db,
        string digest,
        string[] keys,
        string[]? related,
        Leaves leaves
    )
    {
        var (value, display, kind, reference) = leaves;
        var direct = db
            .Set<ScimGroupMemberRecord>()
            .AsNoTracking()
            .Where(edge => edge.InventoryDigest == digest && keys.Contains(edge.GroupKey));

        if (related is not null)
        {
            direct = direct.Where(edge => related.Contains(edge.MemberKey));
        }

        if (!(value && display && kind && reference))
        {
            direct = direct.Where(edge => (value && edge.Value != null)
                || (display && edge.Display != null)
                || (kind && edge.Type != null)
                || (reference && edge.Reference != null));
        }

        return direct
            .OrderBy(edge => edge.Position)
            .Select(edge => new MembershipItem
            {
                Key = edge.GroupKey,
                Value = value
                    ? edge.Value
                    : null,
                Display = display
                    ? edge.Display
                    : null,
                Type = kind
                    ? edge.Type
                    : null,
                Reference = reference
                    ? edge.Reference
                    : null,
            });
    }

    private static IQueryable<GroupItem> GroupRows(
        DbContext db,
        string digest,
        string[] keys,
        string[]? related,
        Leaves leaves
    )
    {
        var (value, display, kind, reference) = leaves;
        var links = db
            .Set<ScimGroupAffiliationRecord>()
            .AsNoTracking();

        if (related is not null)
        {
            links = links.Where(edge => related.Contains(edge.GroupKey));
        }

        return from affiliation in links
            join parent in db.Set<ScimResourceRecord>() on affiliation.GroupKey equals parent.StorageKey
            where affiliation.InventoryDigest == digest
                && parent.InventoryDigest == digest
                && keys.Contains(affiliation.MemberKey)
                && (value || reference || kind || parent.DisplayName != null)
            orderby parent.StorageKey
            select new GroupItem
            {
                Key = affiliation.MemberKey,
                Id = value || reference
                    ? parent.Id
                    : null,
                Endpoint = reference
                    ? parent.ResourceEndpoint
                    : null,
                Display = display
                    ? parent.DisplayName
                    : null,
                Direct = kind && affiliation.Direct,
            };
    }

    private static string? GroupType(
        GroupItem row,
        Leaves leaves
    )
    {
        if (!leaves.Kind)
        {
            return null;
        }

        return row.Direct
            ? ScimCanonicalValues.Direct
            : ScimCanonicalValues.Indirect;
    }

    private static string? GroupAddress(
        GroupItem row,
        Leaves leaves,
        ScimProvisioningScope scope
    )
    {
        if (!leaves.Reference)
        {
            return null;
        }

        if (row is not { Endpoint: { } endpoint, Id: { } id })
        {
            throw new InvalidOperationException("The query selects the group ID and endpoint for a reference.");
        }

        var address = endpoint.Trim('/') + "/" + Uri.EscapeDataString(id);

        return scope.ServiceBase is { } root
            ? root.AbsoluteUri.TrimEnd('/') + "/" + address
            : address;
    }

    private static void Append(
        Dictionary<string, JsonObject> bodies,
        string field,
        string key,
        string? id,
        string? label,
        string? memberType,
        string? address
    )
    {
        var item = new JsonObject();
        if (id is not null)
        {
            item[ScimAttributeNames.Value] = id;
        }

        if (label is not null)
        {
            item[ScimAttributeNames.Display] = label;
        }

        if (memberType is not null)
        {
            item[ScimAttributeNames.Type] = memberType;
        }

        if (address is not null)
        {
            item[ScimAttributeNames.Ref] = address;
        }

        if (item.Count == 0)
        {
            return;
        }

        var body = bodies[key];
        if (body[field] is not JsonArray members)
        {
            members = [];
            body[field] = members;
        }

        members.Add(item);
    }

    /// <summary>The readable subattributes of the membership attribute.</summary>
    private readonly record struct Leaves(
        bool Value,
        bool Display,
        bool Kind,
        bool Reference
    )
    {
        public bool Any => Value || Display || Kind || Reference;
    }

    private sealed class MembershipItem
    {
        public string Key { get; init; } = string.Empty;
        public string? Value { get; init; }
        public string? Display { get; init; }
        public string? Type { get; init; }
        public string? Reference { get; init; }
    }

    private sealed class GroupItem
    {
        public string Key { get; init; } = string.Empty;
        public string? Id { get; init; }
        public string? Endpoint { get; init; }
        public string? Display { get; init; }
        public bool Direct { get; init; }
    }
}
