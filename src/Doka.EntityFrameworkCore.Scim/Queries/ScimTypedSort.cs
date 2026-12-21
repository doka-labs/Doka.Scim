namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimTypedSort
{
    internal static string Resolve(
        ScimIdentitySearchRequest request,
        ScimFilterPath path,
        out ScimOccurrenceField parentField
    )
    {
        var type = request.ResourceType;
        var schema = path.ResolveSchema(type)
                ?.Id
            ?? throw ScimSearchFields.Unsupported();

        if (!type.TryResolveAttribute(schema, path.Attribute, null, out var parent)
            || !type.TryResolveAttribute(schema, path.Attribute, path.SubAttribute, out var leaf)
            || leaf.Type == ScimAttributeType.Complex)
        {
            throw ScimSearchFields.Unsupported();
        }

        var canonical = path.SubAttribute is null
            ? parent.Name
            : parent.Name + "." + leaf.Name;

        if (!(request.CanReadSchema?.Invoke(schema) ?? schema == type.BaseSchema.Id)
            || !request.CanReadField(schema, parent.Name)
            || !request.CanReadField(schema, canonical)
            || parent.RequiresProtectedStorage
            || (parent.MultiValued
                && parent.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary)
                && primary.Type == ScimAttributeType.Boolean
                && (primary.RequiresProtectedStorage
                    || !request.CanReadField(schema, parent.Name + "." + primary.Name)))
            || leaf.RequiresProtectedStorage)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The sort is outside the authorized field scope.");
        }

        parentField = new ScimOccurrenceField(schema, parent.Name, parent);

        return ScimIdentityReservation.KeyFor(type.Name, schema, canonical);
    }

    internal static IQueryable<ScimSearchRow> WithConstants(
        IQueryable<ScimSearchRow> rows,
        IReadOnlyDictionary<string, string> keys
    )
    {
        var row = Expression.Parameter(typeof(ScimSearchRow), "row");
        var type = Expression.Property(row, nameof(ScimSearchRow.Branch));
        Expression key = Expression.Constant(null, typeof(string));
        Expression bucket = Expression.Constant(0L);
        foreach (var pair in keys)
        {
            var match = Expression.Equal(type, Expression.Constant(pair.Key));
            key = Expression.Condition(match, Expression.Constant(pair.Value), key);
            bucket = Expression.Condition(
                match,
                Expression.Constant(ScimIdentitySearchKeys.Bucket(pair.Value)),
                bucket);
        }

        return Project(rows, row, key, bucket);
    }

    internal static IQueryable<ScimSearchRow> Project(
        IQueryable<ScimSearchRow> rows,
        ParameterExpression row,
        Expression key,
        Expression bucket
    )
    {
        var bindings = typeof(ScimSearchRow)
            .GetProperties()
            .Select(property => Expression.Bind(
                property,
                property.Name switch
                {
                    nameof(ScimSearchRow.UsesTypedSort) => Expression.Constant(true),
                    nameof(ScimSearchRow.TypedSort) => key,
                    nameof(ScimSearchRow.TypedBucket) => bucket,
                    _ => Expression.Property(row, property),
                }));

        var projection = Expression.Lambda<Func<ScimSearchRow, ScimSearchRow>>(
            Expression.MemberInit(Expression.New(typeof(ScimSearchRow)), bindings),
            row);

        return rows.Select(projection);
    }

    internal static IQueryable<ScimSearchRow> Join(
        DbContext context,
        IQueryable<ScimSearchRow> rows,
        string[] fields,
        string[] types
    )
    {
        var selected = context
            .Set<ScimAttributeRecord>()
            .AsNoTracking()
            .Where(field => field.IsSortOccurrence && fields.Contains(field.FieldKey));

        return from row in rows
            join attribute in selected on row.Resource.StorageKey equals attribute.StorageKey into values
            from value in values.DefaultIfEmpty()
            select new ScimSearchRow
            {
                Branch = row.Branch,
                Resource = row.Resource,
                Revision = row.Revision,
                ModifiedUtcTicks = row.ModifiedUtcTicks,
                VersionToken = row.VersionToken,
                UserName = row.UserName,
                Active = row.Active,
                UserNameMatch = row.UserNameMatch,
                UserNameSort = row.UserNameSort,
                UserNameBucket = row.UserNameBucket,
                UsesTypedSort = types.Contains(row.Branch),
                TypedSort = value == null
                    ? null
                    : value.ScalarSortKey,
                TypedBucket = value == null
                    ? 0
                    : value.BooleanValue.HasValue
                        ? value.BooleanValue == true
                            ? 1
                            : 0
                        : value.ScalarSortBucket,
            };
    }

    internal static IQueryable<ScimSearchRow> JoinReadable(
        DbContext context,
        IQueryable<ScimSearchRow> rows,
        string branch,
        string field,
        IQueryable<ScimAttributeRecord> parents
    )
    {
        var leaves = context
            .Set<ScimAttributeRecord>()
            .Where(record => record.FieldKey == field);

        var selected = leaves.Where(leaf
            => parents.Any(parent => parent.StorageKey == leaf.StorageKey && parent.NodeNumber == leaf.ParentNumber)
            && !leaves.Any(other
                => other.StorageKey == leaf.StorageKey
                && other.ParentNumber == leaf.ParentNumber
                && other.NodeNumber < leaf.NodeNumber));

        return from row in rows
            join leaf in selected on new
            {
                row.Branch,
                row.Resource.StorageKey,
            } equals new
            {
                Branch = branch,
                leaf.StorageKey,
            } into matches
            from leaf in matches.DefaultIfEmpty()
            select new ScimSearchRow
            {
                Branch = row.Branch,
                Resource = row.Resource,
                Revision = row.Revision,
                ModifiedUtcTicks = row.ModifiedUtcTicks,
                VersionToken = row.VersionToken,
                UserName = row.UserName,
                Active = row.Active,
                UserNameMatch = row.UserNameMatch,
                UserNameSort = row.UserNameSort,
                UserNameBucket = row.UserNameBucket,
                UsesTypedSort = row.UsesTypedSort || row.Branch == branch,
                TypedSort = row.Branch != branch
                    ? row.TypedSort
                    : leaf == null
                        ? null
                        : leaf.ScalarSortKey,
                TypedBucket = row.Branch != branch
                    ? row.TypedBucket
                    : leaf == null
                        ? 0
                        : leaf.BooleanValue.HasValue
                            ? leaf.BooleanValue == true
                                ? 1
                                : 0
                            : leaf.ScalarSortBucket,
            };
    }

    internal static void Prepare(
        IReadOnlyList<ScimAttributeRecord> rows
    )
    {
        // WHY: Node numbers follow parent-before-child insertion order and are stable within this revision.
        var primary = rows
            .Where(row => row.BooleanValue == true
                && row.AttributePath.EndsWith(".primary", StringComparison.OrdinalIgnoreCase))
            .Select(row => row.ParentNumber)
            .ToHashSet();

        var chosen = new Dictionary<(int? Parent, string Field), int>();

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var group = (row.ParentNumber, row.FieldKey);
            if (!chosen.ContainsKey(group)
                || primary.Contains(row.NodeNumber))
            {
                chosen[group] = row.NodeNumber;
            }
        }

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            row.IsSortOccurrence = chosen[(row.ParentNumber, row.FieldKey)] == row.NodeNumber
                && (row.ParentNumber is not { } parent || rows[parent - 1].IsSortOccurrence);

            if (row.BooleanValue.HasValue)
            {
                row.ScalarSortKey = row.BooleanValue.Value
                    ? "01"
                    : "00";
            }

            row.ScalarSortBucket = ScimIdentitySearchKeys.Bucket(row.ScalarSortKey);
        }
    }
}
