namespace Doka.Scim.Protocol.Projection;

public sealed partial class ScimResourceProjection
{
    private static IEnumerable<ScimAttributeDefinition> SchemaFields(
        ScimSchemaDefinition schema,
        ScimResourceTypeDefinition resourceType
    )
    {
        if (schema != resourceType.BaseSchema)
        {
            return schema.Attributes;
        }

        List<ScimAttributeDefinition> common = [];
        foreach (var name in new[]
            {
                ScimAttributeNames.Schemas,
                ScimAttributeNames.Id,
                ScimAttributeNames.Meta,
                ScimAttributeNames.ExternalId,
            })
        {
            if (resourceType.TryResolveAttribute(null, name, null, out var field))
            {
                common.Add(field);
            }
        }

        return common.Concat(schema.Attributes);
    }

    /// <summary>Grants and selects the readable fields of one schema in depth-first order.</summary>
    /// <returns>Each readable field with its path and whether it is a selected explicit-null marker.</returns>
    private List<(ScimAttributeDefinition Field, string Path, bool Marker)> Describe(
        ScimSchemaDefinition schema,
        IEnumerable<ScimAttributeDefinition> fields,
        Func<string, string, bool> canReadField,
        HashSet<string>? requestedParents
    )
    {
        List<(ScimAttributeDefinition Field, string Path, bool Marker)> descriptors = [];
        var pending =
            new Stack<(ScimAttributeDefinition Field, string Path, string? Parent, bool ReturnableParent, bool
                SelectedParent)>();

        foreach (var field in fields
            .DistinctBy(field => field.Name)
            .OrderByDescending(field => field.Name, StringComparer.Ordinal))
        {
            pending.Push((field, field.Name, null, true, true));
        }

        while (pending.TryPop(out var entry))
        {
            if (!canReadField(schema.Id, entry.Path))
            {
                continue;
            }

            _allowedFields.Add((schema.Id, entry.Path));
            var marker = ScimDeviceSchemas.IsExplicitNullMarker(schema, entry.Field);
            var key = schema.Id + ":" + entry.Path;
            var selectedMarker = marker
                && !Matches(_exclude, key, null)
                && (_include is null || Matches(_include, key, null));

            var returnable = entry.ReturnableParent
                && entry.Field.Returned != ScimReturned.Never
                && entry.Field.Mutability != ScimMutability.WriteOnly;

            var visible = returnable
                && (entry.Field.Returned == ScimReturned.Always
                    || (entry.SelectedParent
                        && (Selected(entry.Field, schema.Id, entry.Path, entry.Parent, requestedParents)
                            || selectedMarker)));

            descriptors.Add((entry.Field, entry.Path, selectedMarker));
            if (visible)
            {
                Select(schema.Id, entry.Field, entry.Path, entry.Parent);
            }

            foreach (var child in entry.Field.SubAttributes.OrderByDescending(
                field => field.Name,
                StringComparer.Ordinal))
            {
                pending.Push((child, entry.Path + "." + child.Name, entry.Path, returnable, visible));
            }
        }

        return descriptors;
    }

    /// <summary>Selects a visible field and, for an always-returned field, every ancestor.</summary>
    private void Select(
        string schemaId,
        ScimAttributeDefinition field,
        string path,
        string? parent
    )
    {
        _selectedFields.Add((schemaId, path));
        if (field.Returned != ScimReturned.Always)
        {
            return;
        }

        var ancestor = parent;
        while (ancestor is not null
            && _selectedFields.Add((schemaId, ancestor)))
        {
            var dot = ancestor.LastIndexOf('.');
            ancestor = dot < 0
                ? null
                : ancestor[..dot];
        }
    }

    private void AddFieldRules(
        ScimSchemaDefinition schema,
        List<(ScimAttributeDefinition Field, string Path, bool Marker)> descriptors,
        List<string[]> rules
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptors.Count; index++)
        {
            var (field, path, marker) = descriptors[index];
            if (IncludesField(schema.Id, path))
            {
                rules.Add(
                [
                    schema.Id, path, field.Type.ToString(), field.MultiValued
                        ? "many"
                        : "one",
                    marker
                        ? "null"
                        : "value",
                ]);
            }
        }
    }

    private bool Selected(
        ScimAttributeDefinition field,
        string schemaId,
        string path,
        string? parent,
        HashSet<string>? requestedParents
    )
    {
        if (field.Returned == ScimReturned.Never
            || field.Mutability == ScimMutability.WriteOnly
            || !_allowedFields.Contains((schemaId, path)))
        {
            return false;
        }

        if (_allGranted)
        {
            return true;
        }

        var key = schemaId + ":" + path;
        var parentKey = parent is null
            ? null
            : schemaId + ":" + parent;

        var requested = Matches(_include, key, parentKey);
        var supplied = Matches(_supplied, key, parentKey);
        if (field.Returned != ScimReturned.Always)
        {
            if (Matches(_exclude, key, parentKey))
            {
                return false;
            }

            var descendant = field.Type == ScimAttributeType.Complex && requestedParents?.Contains(key) == true;
            if ((_include is not null && !requested && !descendant)
                || (field.Returned == ScimReturned.Request && !requested && !supplied && !descendant))
            {
                return false;
            }
        }

        return true;
    }

    private HashSet<string>? Bind(
        IEnumerable<string>? paths,
        HashSet<string>? requestedParents = null
    )
    {
        if (paths is null)
        {
            return null;
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var text in paths)
        {
            if (!ScimFilterParser.TryParsePath(text, out var path))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidPath,
                    "Invalid attribute selection.");
            }

            if (_resourceType.TryResolveAttribute(path.Schema, path.Attribute, path.SubAttribute, out _)
                || (path.Schema is not null
                    && path.SubAttribute is null
                    && _resourceType.Extensions.Any(extension
                        => ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, path.Schema, out var method)
                        && method.TryGetAttribute(path.Attribute, out _))))
            {
                var parent = (path.Schema ?? _resourceType.BaseSchema.Id) + ":" + path.Attribute;
                set.Add(
                    path.SubAttribute is null
                        ? parent
                        : parent + "." + path.SubAttribute);

                if (path.SubAttribute is not null)
                {
                    requestedParents?.Add(parent);
                }
            }
        }

        return set;
    }

    private static bool Matches(
        HashSet<string>? set,
        string key,
        string? parent
    ) => set is not null && (set.Contains(key) || (parent is not null && set.Contains(parent)));
}
