namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimAttributeRepository
{
    internal static async Task StageCreateAsync(
        DbContext db,
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        ScimCreateSession session,
        Uri? serviceBase,
        IEnumerable<ScimResourceTypeDefinition>? referenceTypes,
        JsonElement? assignedBody,
        CancellationToken cancellationToken
    )
    {
        var desired = BuildRows(
            resource,
            type,
            input,
            serviceBase,
            referenceTypes,
            assignedBody,
            ScimTextOrderOptions.Of(db));

        await ScimUniqueAttributes
            .StageAsync(
                db,
                resource,
                type,
                desired,
                false,
                session,
                cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in desired)
        {
            session.Approve(db.Add(row));
        }
    }

    internal static async Task StageReplaceAsync(
        DbContext db,
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        ScimCreateSession session,
        Uri? serviceBase,
        IEnumerable<ScimResourceTypeDefinition>? referenceTypes,
        JsonElement? assignedBody,
        CancellationToken cancellationToken
    )
    {
        var desired = BuildRows(
            resource,
            type,
            input,
            serviceBase,
            referenceTypes,
            assignedBody,
            ScimTextOrderOptions.Of(db));

        var existing = await Existing(db, resource)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        await ScimUniqueAttributes
            .StageAsync(
                db,
                resource,
                type,
                desired,
                true,
                session,
                cancellationToken)
            .ConfigureAwait(false);

        var byNumber = existing.ToDictionary(row => row.NodeNumber);
        foreach (var row in desired)
        {
            if (byNumber.Remove(row.NodeNumber, out var previous))
            {
                var entry = db.Entry(previous);
                entry.CurrentValues.SetValues(row);
                if (entry.State == EntityState.Modified)
                {
                    session.Approve(entry);
                }
            }
            else
            {
                session.Approve(db.Add(row));
            }
        }

        foreach (var obsolete in byNumber.Values.OrderByDescending(row => row.NodeNumber))
        {
            session.Approve(db.Remove(obsolete));
        }
    }

    internal static async Task StageDeleteAsync(
        DbContext db,
        ScimResourceRecord resource,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        await ScimUniqueAttributes
            .DeleteAsync(db, resource, session, cancellationToken)
            .ConfigureAwait(false);

        var rows = await Existing(db, resource)
            .OrderByDescending(row => row.NodeNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            session.Approve(db.Remove(row));
        }
    }

    private static IQueryable<ScimAttributeRecord> Existing(
        DbContext db,
        ScimResourceRecord resource
    )
    {
        if (resource.StorageKey != ScimIdentityReservation.KeyFor(resource.TenantId, resource.SourceId, resource.Id))
        {
            throw new InvalidOperationException("The attributes do not belong to this scoped resource.");
        }

        return db
            .Set<ScimAttributeRecord>()
            .AsTracking()
            .Where(row => row.StorageKey == resource.StorageKey);
    }

    private static List<ScimAttributeRecord> BuildRows(
        ScimResourceRecord resource,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        Uri? serviceBase,
        IEnumerable<ScimResourceTypeDefinition>? referenceTypes,
        JsonElement? assignedBody,
        ScimTextOrder order
    )
    {
        if (resource.ResourceType != type.Name
            || resource.BaseSchemaId != type.BaseSchema.Id
            || resource.StorageKey != ScimIdentityReservation.KeyFor(resource.TenantId, resource.SourceId, resource.Id))
        {
            throw new InvalidOperationException("The attributes do not belong to this scoped resource.");
        }

        List<ScimAttributeRecord> rows = [];
        var body = assignedBody ?? input.WritableAttributes;
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in body
            .GetProperty(ScimAttributeNames.Schemas)
            .EnumerateArray())
        {
            var schema = FindSchema(type, id.GetString());
            if (!declared.Add(schema.Id))
            {
                throw new InvalidOperationException("A bound schema was supplied twice.");
            }

            var root = AddRow(
                rows,
                resource,
                schema.Id,
                "",
                null,
                null,
                0);

            if (schema == type.BaseSchema)
            {
                WriteObject(
                    rows,
                    resource,
                    type,
                    schema,
                    body,
                    root,
                    true);
            }
            else if (body.TryGetProperty(schema.Id, out var fields))
            {
                WriteObject(
                    rows,
                    resource,
                    type,
                    schema,
                    fields,
                    root,
                    false);
            }
        }

        if (!declared.Contains(type.BaseSchema.Id))
        {
            throw new InvalidOperationException("The bound input does not declare its resource type's base schema.");
        }

        ScimReferenceComparison? references = null;
        foreach (var row in rows.Where(record => record.DataType == ScimAttributeType.Reference))
        {
            var field = StoredField(type, row);

            // WHY: The null-coalescing assignment reads the declarations at most once across all rows.
            // ReSharper disable once PossibleMultipleEnumeration
            references ??= ScimTypedScalarPredicate.References(serviceBase, type, referenceTypes);
            var canonical = references.GetAssignedKey(row.ReadReference(), field);
            row.ManagerTargetKey = row.GetManagerTargetKey(resource.TenantId, resource.SourceId, references);
            row.ReferenceMatchKey = ScimIdentitySearchKeys.Match(canonical);
            row.ScalarSortKey = ScimIdentitySearchKeys.Sort(canonical, true, order);
        }

        foreach (var row in rows.Where(record => record.DataType == ScimAttributeType.Text))
        {
            PrepareTextOrder(type, row, order);
        }

        ScimTypedSort.Prepare(rows);

        return rows;
    }

    /// <summary>
    ///     Prepares the order key of a stored case-exact value and reports whether the attribute is case exact.
    /// </summary>
    internal static bool PrepareTextOrder(
        ScimResourceTypeDefinition type,
        ScimAttributeRecord row,
        ScimTextOrder order
    )
    {
        if (StoredField(type, row).CaseExact != true)
        {
            return false;
        }

        // WHY: The match key of a case-exact value holds its unchanged scalars, for a reference those of its
        // canonical URI, so the order key needs no service base.
        row.ScalarSortKey = ScimIdentitySearchKeys.SortMatched(
            row.DataType == ScimAttributeType.Reference
                ? row.ReferenceMatchKey
                : row.ScalarMatchKey,
            order);

        row.ScalarSortBucket = ScimIdentitySearchKeys.Bucket(row.ScalarSortKey);

        return true;
    }

    // WHY: Only the resource-specific columns in the core provisioning tables are excluded from generic storage.
    private static bool IsDedicated(
        ScimResourceTypeDefinition type,
        string name
    ) => name is ScimAttributeNames.Id
            or ScimAttributeNames.Meta
            or ScimAttributeNames.Schemas
            or ScimAttributeNames.ExternalId
        || (type.BaseSchema.Id == ScimIdentitySchemas.User.Id
            && name is ScimAttributeNames.UserName
                or ScimAttributeNames.DisplayName
                or ScimAttributeNames.Active
                or ScimAttributeNames.Groups)
        || (type.BaseSchema.Id == ScimIdentitySchemas.Group.Id
            && name is ScimAttributeNames.DisplayName or ScimAttributeNames.Members)
        || (name == ScimAttributeNames.Groups
            && (type.BaseSchema.Id == ScimDeviceSchemas.Device.Id
                || type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id));

    private static ScimAttributeDefinition StoredField(
        ScimResourceTypeDefinition type,
        ScimAttributeRecord row
    )
    {
        var schema = type
            .Extensions
            .Select(entry => entry.Schema)
            .Prepend(type.BaseSchema)
            .FirstOrDefault(candidate => candidate.Id == row.SchemaId);

        if (schema is null)
        {
            foreach (var extension in type.Extensions)
            {
                if (ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, row.SchemaId, out schema))
                {
                    break;
                }
            }
        }

        var components = row.AttributePath.Split('.');
        if (schema is null
            || !schema.TryGetAttribute(components[0], out var field))
        {
            throw UnknownField();
        }

        for (var i = 1; i < components.Length; i++)
        {
            if (!field.TryGetSubAttribute(components[i], out field))
            {
                throw UnknownField();
            }
        }

        return field;
    }

    private static ScimSchemaDefinition FindSchema(
        ScimResourceTypeDefinition type,
        string? id
    ) => type.BaseSchema.Id == id
        ? type.BaseSchema
        : type.Extensions.FirstOrDefault(e => e.Schema.Id == id)
            ?.Schema
        ?? throw UnknownField();

    private static InvalidOperationException UnknownField()
        => new("A stored attribute does not match the registered resource schema.");

    internal static string[] PermittedFields(
        ScimResourceTypeDefinition type,
        Func<string, bool>? canReadSchema,
        Func<string, string, bool> canReadField
    )
    {
        List<string> result = [];
        var direct = type
            .Extensions
            .Select(item => item.Schema)
            .Prepend(type.BaseSchema);

        var nested = ScimDeviceSchemas.BlePairingMethods.Where(method => type.Extensions.Any(extension
            => (canReadSchema?.Invoke(extension.Schema.Id) ?? false)
            && ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, method.Id, out _)));

        foreach (var schema in direct.Concat(nested))
        {
            if (!(canReadSchema?.Invoke(schema.Id) ?? schema == type.BaseSchema))
            {
                continue;
            }

            result.Add(ScimIdentityReservation.KeyFor(type.Name, schema.Id, string.Empty));
            var pending =
                new Stack<(ScimAttributeDefinition Attribute, string Path)>(
                    schema.Attributes.Select(field => (field, field.Name)));

            while (pending.TryPop(out var entry))
            {
                var (field, path) = entry;
                if (field.Mutability == ScimMutability.WriteOnly
                    || field.Returned == ScimReturned.Never
                    || field.RequiresProtectedStorage
                    || !canReadField(schema.Id, path))
                {
                    continue;
                }

                result.Add(ScimIdentityReservation.KeyFor(type.Name, schema.Id, path));
                foreach (var child in field.SubAttributes)
                {
                    pending.Push((child, path + "." + child.Name));
                }
            }
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return result.ToArray();
    }
}
