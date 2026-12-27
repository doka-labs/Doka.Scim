namespace Doka.Scim.Protocol.Channels;

/// <summary>Compiled field table of one channel for one resource type, keyed by schema URI and field path.</summary>
internal sealed class ScimChannelResourcePolicy
{
    // WHY: Every table is keyed by schema URI, then by field path. Checks run for each field of each response, so
    // the lookups compose no keys, except for a type value outside ASCII; the compile step fills the tables once.
    private readonly Dictionary<string, Dictionary<string, ScimChannelFieldAccess>> _containers =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Dictionary<string, Dictionary<string, int>>> _elementRanks =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Dictionary<string, Dictionary<string, ScimChannelFieldAccess>>> _elements =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Dictionary<string, ScimChannelFieldAccess>> _fields = new(
        StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Dictionary<string, int>> _ranks = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _readableSchemas = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Dictionary<string, ScimChannelFieldAccess>> _whole = new(
        StringComparer.OrdinalIgnoreCase);

    internal ScimChannelResourcePolicy(
        ScimResourceTypeDefinition type
    )
    {
        Type = type;
        foreach (var name in ImplicitFields)
        {
            if (type.TryResolveAttribute(null, name, null, out var field))
            {
                Grant(type.BaseSchema.Id, name, field, null, ScimChannelFieldAccess.Read, null);
            }
        }
    }

    /// <summary>
    ///     Gets the fields every channel sees on each resource of a granted type, whatever operations it lists.
    /// </summary>
    /// <remarks>
    ///     WHY: RFC 7643 section 3.1 returns id and meta always, and RFC 7644 section 3.3 answers a create with the
    ///     location and representation of the new resource, so a channel that only writes still receives them.
    /// </remarks>
    private static ImmutableArray<string> ImplicitFields { get; } =
        [ScimAttributeNames.Id, ScimAttributeNames.Schemas, ScimAttributeNames.Meta];

    internal ScimResourceTypeDefinition Type { get; }

    /// <summary>Gets the granted write paths by schema URI, path and type value, in grant order.</summary>
    internal List<(string Schema, string Path, string? TypeValue)> Writes { get; } = [];

    internal bool CanReadSchema(
        string schema
    ) => _readableSchemas.Contains(schema);

    internal bool CanReadField(
        string schema,
        string path
    ) => (Access(_fields, schema, path) & ScimChannelFieldAccess.Read) != 0;

    internal bool CanWriteField(
        string schema,
        string path
    ) => (Access(_fields, schema, path) & ScimChannelFieldAccess.Write) != 0;

    /// <summary>
    ///     Checks write access to a field as a value: a granted field, or a complex attribute with at least one
    ///     writable sub-attribute.
    /// </summary>
    /// <remarks>
    ///     WHY: A write check decides on the complex attribute before it compares its sub-attributes one by one. A
    ///     channel that may write only <c>name.givenName</c> passes the attribute check, and every sub-attribute it
    ///     may not write must still keep its value. The schemas list of a channel that writes is writable for the
    ///     same reason: dropping an extension removes its attributes, which the change check refuses for every
    ///     attribute the channel may not write.
    /// </remarks>
    internal bool CanWriteValue(
        string schema,
        string path
    ) => ((Access(_fields, schema, path) | Access(_containers, schema, path)) & ScimChannelFieldAccess.Write) != 0;

    /// <summary>Checks one element of a multi-valued attribute by the value of its <c>type</c> sub-attribute.</summary>
    internal bool CanReadElement(
        string schema,
        string path,
        string? type
    ) => (ElementAccess(schema, path, type) & ScimChannelFieldAccess.Read) != 0;

    /// <summary>Checks one element of a multi-valued attribute by the value of its <c>type</c> sub-attribute.</summary>
    internal bool CanWriteElement(
        string schema,
        string path,
        string? type
    ) => (ElementAccess(schema, path, type) & ScimChannelFieldAccess.Write) != 0;

    /// <summary>
    ///     Gets the rank of a written field: the rank of its type value or path, else the rank of its attribute, or
    ///     null when no write grant of the field carries a rank.
    /// </summary>
    internal int? Rank(
        string schema,
        string path,
        string? typeValue
    )
    {
        if (typeValue is not null
            && _elementRanks.TryGetValue(schema, out var elements)
            && elements.TryGetValue(path, out var types)
            && types.TryGetValue(typeValue, out var element))
        {
            return element;
        }

        if (!_ranks.TryGetValue(schema, out var ranks))
        {
            return null;
        }

        if (ranks.TryGetValue(path, out var rank))
        {
            return rank;
        }

        var dot = path.IndexOf('.', StringComparison.Ordinal);

        return dot > 0 && ranks.TryGetValue(path[..dot], out var parentRank)
            ? parentRank
            : null;
    }

    /// <summary>Grants a field and its sub-attributes, optionally restricted to elements of one type value.</summary>
    internal void Grant(
        string schema,
        string path,
        ScimAttributeDefinition field,
        string? parent,
        ScimChannelFieldAccess access,
        string? typeValue,
        int? rank = null
    )
    {
        if (typeValue is null)
        {
            Add(_whole, schema, path, access);
        }
        else
        {
            var types = Types(_elements, schema, path, field);
            types[typeValue] = types.GetValueOrDefault(typeValue) | access;
        }

        if ((access & ScimChannelFieldAccess.Write) != 0)
        {
            Writes.Add((schema, path, typeValue));
            if (rank is { } value)
            {
                if (typeValue is null)
                {
                    Table(_ranks, schema)[path] = value;
                }
                else
                {
                    Types(_elementRanks, schema, path, field)[typeValue] = value;
                }
            }
        }

        Add(_fields, schema, path, access);
        foreach (var child in field.SubAttributes)
        {
            var childAccess = child.Mutability == ScimMutability.ReadOnly
                ? access & ScimChannelFieldAccess.Read
                : access;

            Add(_fields, schema, path + "." + child.Name, childAccess);
        }

        // WHY: Readers decide on the parent before they visit its sub-attributes, so a readable sub-attribute makes
        // its parent readable as a container. The parent's other sub-attributes keep their own entries, and write
        // access is never widened to the whole parent.
        if (parent is not null)
        {
            Add(_fields, schema, parent, access & ScimChannelFieldAccess.Read);
            Add(_containers, schema, parent, access & ScimChannelFieldAccess.Write);
        }

        if ((access & ScimChannelFieldAccess.Read) != 0)
        {
            _readableSchemas.Add(schema);
        }

        if ((access & ScimChannelFieldAccess.Write) != 0)
        {
            Add(_containers, Type.BaseSchema.Id, ScimAttributeNames.Schemas, ScimChannelFieldAccess.Write);
        }
    }

    /// <summary>
    ///     Gets the type values whose elements of a multi-valued attribute the access covers, or null when it covers
    ///     every element because no grant names a type value of the attribute or a grant covers the whole attribute.
    /// </summary>
    internal IReadOnlySet<string>? ElementTypes(
        string schema,
        string path,
        ScimChannelFieldAccess access
    )
    {
        if (!_elements.TryGetValue(schema, out var paths)
            || !paths.TryGetValue(path, out var types)
            || (Access(_whole, schema, path) & access) != 0)
        {
            return null;
        }

        return types
            .Where(pair => (pair.Value & access) != 0)
            .Select(pair => pair.Key)
            .ToHashSet(types.Comparer);
    }

    /// <summary>Checks whether two type values of a granted attribute are spellings of the same one.</summary>
    internal bool IsSameType(
        string schema,
        string path,
        string left,
        string right
    ) => _elements.TryGetValue(schema, out var paths)
        && paths.TryGetValue(path, out var types)
        && types.Comparer.Equals(left, right);

    private ScimChannelFieldAccess ElementAccess(
        string schema,
        string path,
        string? type
    )
    {
        // WHY: Without a grant per type value, the elements follow the attribute; a grant of a sub-attribute such
        // as emails.value then covers the elements of every type.
        if (!_elements.TryGetValue(schema, out var paths)
            || !paths.TryGetValue(path, out var types))
        {
            return Access(_fields, schema, path) | Access(_containers, schema, path);
        }

        var access = Access(_whole, schema, path);
        if (type is not null)
        {
            access |= types.GetValueOrDefault(type);
        }

        return access;
    }

    /// <summary>Returns the table per type value of a multi-valued attribute, created on first use.</summary>
    private static Dictionary<string, TValue> Types<TValue>(
        Dictionary<string, Dictionary<string, Dictionary<string, TValue>>> table,
        string schema,
        string path,
        ScimAttributeDefinition field
    )
    {
        var paths = Table(table, schema);
        if (!paths.TryGetValue(path, out var types))
        {
            types = new Dictionary<string, TValue>(ScimTypeValueComparer.Of(field));
            paths.Add(path, types);
        }

        return types;
    }

    private static ScimChannelFieldAccess Access(
        Dictionary<string, Dictionary<string, ScimChannelFieldAccess>> table,
        string schema,
        string path
    ) => table.TryGetValue(schema, out var paths)
        ? paths.GetValueOrDefault(path, ScimChannelFieldAccess.Hidden)
        : ScimChannelFieldAccess.Hidden;

    private static void Add(
        Dictionary<string, Dictionary<string, ScimChannelFieldAccess>> table,
        string schema,
        string path,
        ScimChannelFieldAccess access
    )
    {
        var paths = Table(table, schema);
        paths[path] = paths.GetValueOrDefault(path) | access;
    }

    private static Dictionary<string, TValue> Table<TValue>(
        Dictionary<string, Dictionary<string, TValue>> table,
        string schema
    )
    {
        if (!table.TryGetValue(schema, out var paths))
        {
            paths = new Dictionary<string, TValue>(StringComparer.OrdinalIgnoreCase);
            table.Add(schema, paths);
        }

        return paths;
    }
}
