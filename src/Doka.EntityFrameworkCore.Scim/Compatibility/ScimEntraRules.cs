namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimEntraRules
{
    private static readonly string s_work =
        ScimIdentitySearchKeys.Match(ScimStringComparison.GetKey(ScimCanonicalValues.Work, false));

    internal static async Task<IReadOnlyList<ScimEntraConflictResource>?> CheckInventoryAsync(
        DbContext db,
        ScimProvisioningScope scope,
        IScimEntraProfileAuthority authority,
        CancellationToken cancellationToken
    )
    {
        var inventory = ScimEntraBindingState.Key(scope);
        var resources = db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(row => row.InventoryDigest == inventory);

        var groups =
            resources.Where(row => row.BaseSchemaId == ScimIdentitySchemas.Group.Id && row.DisplayMatch != null);

        var duplicates = groups
            .Where(row => groups.Any(other => other.StorageKey != row.StorageKey
                && other.DisplayBucket == row.DisplayBucket
                && other.DisplayMatch == row.DisplayMatch))
            .Select(row => row.Id);

        var nodes = db
            .Set<ScimAttributeRecord>()
            .AsNoTracking();

        // WHY: Custom resource types can share the User schema while having different indexed field keys.
        var collation = ScimSqlCollation.Ordinal(db.Database.ProviderName);
        var userFields =
            nodes.Where(row => EF.Functions.Collate(row.SchemaId, collation) == ScimIdentitySchemas.User.Id);

        var work = userFields.Where(row
            => EF.Functions.Collate(row.AttributePath, collation) == ScimAttributePaths.EmailsType
            && row.ScalarMatchKey == s_work
            && userFields.Any(sibling => sibling.StorageKey == row.StorageKey
                && sibling.ParentNumber == row.ParentNumber
                && EF.Functions.Collate(sibling.AttributePath, collation) == ScimAttributePaths.EmailsValue
                && sibling.HasAssignedValue));

        var users = resources
            .Where(row => row.BaseSchemaId == ScimIdentitySchemas.User.Id
                && work.Count(email => email.StorageKey == row.StorageKey) > 1)
            .Select(row => row.Id);

        bool GroupFields() => scope.CanReadField(ScimIdentitySchemas.Group.Id, ScimAttributeNames.Id)
            && scope.CanReadField(ScimIdentitySchemas.Group.Id, ScimAttributeNames.DisplayName);

        bool UserFields() => scope.CanReadField(ScimIdentitySchemas.User.Id, ScimAttributeNames.Id)
            && scope.CanReadField(ScimIdentitySchemas.User.Id, ScimAttributeNames.Emails)
            && scope.CanReadField(ScimIdentitySchemas.User.Id, ScimAttributePaths.EmailsType)
            && scope.CanReadField(ScimIdentitySchemas.User.Id, ScimAttributePaths.EmailsValue);

        var groupConflicts = await ScanAsync(duplicates, GroupFields(), cancellationToken)
            .ConfigureAwait(false);

        var userConflicts = await ScanAsync(users, UserFields(), cancellationToken)
            .ConfigureAwait(false);

        if (!groupConflicts.Found
            && !userConflicts.Found)
        {
            return null;
        }

        List<ScimEntraConflictResource> result = [];
        if (GroupFields())
        {
            Add(groupConflicts.Ids, ScimEntraConflict.GroupDisplayName);
        }

        if (UserFields())
        {
            Add(userConflicts.Ids, ScimEntraConflict.UserWorkEmails);
        }

        return result;

        void Add(
            IEnumerable<string> ids,
            ScimEntraConflict rule
        )
        {
            foreach (var id in ids.Where(id => authority.CanInspect(scope, rule, id)))
            {
                result.Add(new ScimEntraConflictResource(rule, id));
            }
        }
    }

    private static async Task<(bool Found, IReadOnlyList<string> Ids)> ScanAsync(
        IQueryable<string> conflicts,
        bool canReadFields,
        CancellationToken cancellationToken
    )
    {
        if (!canReadFields)
        {
            return (await conflicts
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false), []);
        }

        var ids = await conflicts
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return (ids.Count != 0, ids);
    }

    internal static async Task ValidateAsync(
        DbContext db,
        IScimEntraProfileAuthority? authority,
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        JsonElement fields,
        CancellationToken cancellationToken
    )
    {
        if (resource.BaseSchemaId != ScimIdentitySchemas.Group.Id
            && resource.BaseSchemaId != ScimIdentitySchemas.User.Id)
        {
            return;
        }

        if (string.IsNullOrEmpty(
            await ScimEntraBindingState
                .ActiveAsync(db, scope, cancellationToken)
                .ConfigureAwait(false)))
        {
            return;
        }

        ScimEntraConflict? conflict = null;
        if (resource.BaseSchemaId == ScimIdentitySchemas.Group.Id
            && fields.TryGetProperty(ScimAttributeNames.DisplayName, out var name))
        {
            var value = ScimStringComparison.GetKey(name.GetRequiredString(), false);
            var match = ScimIdentitySearchKeys.Match(value);
            var bucket = ScimIdentitySearchKeys.Bucket(ScimIdentitySearchKeys.Sort(value));
            if (await db
                .Set<ScimResourceRecord>()
                .AsNoTracking()
                .AnyAsync(
                    row => row.InventoryDigest == resource.InventoryDigest
                        && row.DisplayBucket == bucket
                        && row.BaseSchemaId == resource.BaseSchemaId
                        && row.StorageKey != resource.StorageKey
                        && row.DisplayMatch == match,
                    cancellationToken)
                .ConfigureAwait(false))
            {
                conflict = ScimEntraConflict.GroupDisplayName;
            }
        }
        else if (fields.TryGetProperty(ScimAttributeNames.Emails, out var emails)
            && emails
                .EnumerateArray()
                .Count(email => email.TryGetProperty(ScimAttributeNames.Type, out var type)
                    && type.ValueKind == JsonValueKind.String
                    && ScimStringComparison.GetKey(type.GetRequiredString(), false) == ScimCanonicalValues.Work
                    && email.TryGetProperty(ScimAttributeNames.Value, out var address)
                    && address.ValueKind == JsonValueKind.String)
            > 1)
        {
            conflict = ScimEntraConflict.UserWorkEmails;
        }

        if (conflict is { } rule)
        {
            throw WriteConflict(authority, rule);
        }
    }

    private static ScimProtocolException WriteConflict(
        IScimEntraProfileAuthority? authority,
        ScimEntraConflict rule
    )
    {
        if (authority is null)
        {
            return new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The compatibility conflict policy is unavailable.");
        }

        var detail = authority.DescribeWriteConflict(rule)
            ?? "The resource conflicts with a rule of the active compatibility profile.";

        // WHY: A group name held by another group is a value already in use (RFC 7644 sections 3.3 and 3.12).
        // Several work addresses are a defect inside the submitted resource; no other resource holds the value.
        return rule == ScimEntraConflict.GroupDisplayName
            ? new ScimProtocolException(ScimHttpStatusCodes.Conflict, ScimErrorKeywords.Uniqueness, detail)
            : new ScimProtocolException(ScimHttpStatusCodes.BadRequest, ScimErrorKeywords.InvalidValue, detail);
    }
}
