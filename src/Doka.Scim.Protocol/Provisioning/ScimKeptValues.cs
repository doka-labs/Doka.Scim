namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     The stored values a channel write leaves alone because the customer format cannot name them, whether or not
///     the channel may read them, and the stored <c>$ref</c> values that a changed identifier makes stale.
/// </summary>
/// <remarks>
///     WHY: A channel may write a field it cannot read, so the body it builds from what it reads lacks that value and
///     would remove it. RFC 7644 section 3.5.1 lets the server consider which attributes the client has access to or
///     understands. The store restores the values inside the write transaction: they never pass through the channel,
///     and the version of the channel does not cover them.
///     https://www.rfc-editor.org/rfc/rfc7644#section-3.5.1
/// </remarks>
internal sealed class ScimKeptValues
{
    private readonly Func<JsonObject, bool> _keepsMember;
    private readonly IReadOnlyList<(string SchemaId, string Attribute)> _references;
    private readonly IReadOnlySet<(string SchemaId, string Path)>? _written;

    private ScimKeptValues(
        IReadOnlySet<(string SchemaId, string Path)>? written,
        IReadOnlyList<(string SchemaId, string Attribute)> references,
        Func<JsonObject, bool> keepsMember
    )
    {
        _written = written;
        _references = references;
        _keepsMember = keepsMember;
    }

    /// <summary>Keeps every attribute outside the written ones and the selected members of a Group.</summary>
    /// <param name="written">
    ///     The attributes the format names, by schema URI and by attribute name or <c>attribute.subAttribute</c>.
    /// </param>
    /// <param name="keepsMember">Selects the members the format cannot name.</param>
    internal static ScimKeptValues Outside(
        IEnumerable<(string SchemaId, string Path)> written,
        Func<JsonObject, bool> keepsMember
    ) => new(written.ToHashSet(), [], keepsMember);

    /// <summary>Keeps only the selected members of a Group.</summary>
    internal static ScimKeptValues Members(
        Func<JsonObject, bool> keepsMember
    ) => new(null, [], keepsMember);

    /// <summary>
    ///     Keeps the selected members of a Group in a PATCH and drops the <c>$ref</c> beside a changed identifier.
    /// </summary>
    /// <param name="references">
    ///     The references whose identifier the format names without their <c>$ref</c>, by schema URI and attribute
    ///     name.
    /// </param>
    /// <param name="keepsMember">Selects the members the format cannot name.</param>
    internal static ScimKeptValues Patch(
        IEnumerable<(string SchemaId, string Attribute)> references,
        Func<JsonObject, bool> keepsMember
    ) => new(null, references.ToArray(), keepsMember);

    /// <summary>Puts the kept values that the desired body lacks or changes back into it.</summary>
    /// <param name="type">The resource type.</param>
    /// <param name="previous">The stored body.</param>
    /// <param name="desired">The body the write would store; changed in place.</param>
    /// <param name="operations">Receives the SCIM PATCH operation that adds the restored members.</param>
    /// <returns>The restored attributes, qualified by their schema when that is an extension.</returns>
    internal IReadOnlyList<string> Restore(
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        JsonArray operations
    )
    {
        List<string> restored = [];
        if (_written is not null)
        {
            RestoreAttributes(type.BaseSchema.Id, BaseAttributes(type), previous, desired, string.Empty, restored);
            foreach (var schema in type.Extensions.Select(extension => extension.Schema))
            {
                RestoreExtension(schema, previous, desired, restored);
            }
        }

        if (type.BaseSchema.Id == ScimIdentitySchemas.Group.Id
            && RestoreMembers(previous, desired, operations))
        {
            restored.Add(ScimAttributeNames.Members);
        }

        return restored;
    }

    /// <summary>
    ///     Removes the stored <c>$ref</c> of every reference whose identifier the PATCH changed or removed.
    /// </summary>
    /// <remarks>
    ///     WHY: A SCIM PATCH leaves a sub-attribute it does not name unchanged, so the old <c>$ref</c> would
    ///     contradict the new identifier. A SCIM client names both, but the customer format has no <c>$ref</c>. Only
    ///     the write transaction knows whether the identifier really changes.
    ///     https://www.rfc-editor.org/rfc/rfc7644#section-3.5.2.3
    /// </remarks>
    /// <param name="type">The resource type.</param>
    /// <param name="previous">The stored body.</param>
    /// <param name="desired">The body the write would store; changed in place.</param>
    /// <param name="operations">Receives a SCIM PATCH operation for each removed <c>$ref</c>.</param>
    internal void DropStaleReferences(
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        JsonArray operations
    )
    {
        foreach (var (schemaId, attribute) in _references)
        {
            var root = schemaId == type.BaseSchema.Id;
            var before = root
                ? previous
                : previous[schemaId] as JsonObject;

            var after = root
                ? desired
                : desired[schemaId] as JsonObject;

            if (before?[attribute] is not JsonObject stored
                || after?[attribute] is not JsonObject written
                || !ChangesValue(stored, written)
                || !written.Remove(ScimAttributeNames.Ref))
            {
                continue;
            }

            operations.Add(
                new JsonObject
                {
                    [ScimMessageMembers.Op] = ScimPatchOperations.Remove,
                    [ScimMessageMembers.Path] = (root
                            ? string.Empty
                            : schemaId + ":")
                        + attribute
                        + "."
                        + ScimAttributeNames.Ref,
                });

            if (written.Count == 0)
            {
                after.Remove(attribute);
            }
        }
    }

    private static IEnumerable<ScimAttributeDefinition> BaseAttributes(
        ScimResourceTypeDefinition type
    ) => type.TryResolveAttribute(null, ScimAttributeNames.ExternalId, null, out var external)
        ? type
            .BaseSchema
            .Attributes
            .Where(attribute => attribute.Name != external.Name)
            .Append(external)
        : type.BaseSchema.Attributes;

    private void RestoreExtension(
        ScimSchemaDefinition schema,
        JsonObject previous,
        JsonObject desired,
        List<string> restored
    )
    {
        if (previous[schema.Id] is not JsonObject stored)
        {
            return;
        }

        var attached = desired[schema.Id] as JsonObject;
        var target = attached ?? [];
        RestoreAttributes(schema.Id, schema.Attributes, stored, target, schema.Id + ":", restored);
        if (attached is not null
            || target.Count == 0)
        {
            return;
        }

        desired[schema.Id] = target;
        var schemas = (desired[ScimAttributeNames.Schemas] as JsonArray ?? [])
            .Select(id => id?.GetValue<string>())
            .OfType<string>()
            .Append(schema.Id)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        desired[ScimAttributeNames.Schemas] = JsonSerializer.SerializeToNode(schemas);
    }

    private void RestoreAttributes(
        string schemaId,
        IEnumerable<ScimAttributeDefinition> attributes,
        JsonObject stored,
        JsonObject target,
        string prefix,
        List<string> restored
    )
    {
        foreach (var attribute in attributes)
        {
            if (attribute.Mutability == ScimMutability.ReadOnly
                || Writes(schemaId, attribute.Name)
                || stored[attribute.Name] is not { } value)
            {
                continue;
            }

            if (!attribute.SubAttributes.Any(child => Writes(schemaId, attribute.Name + "." + child.Name)))
            {
                if (Set(target, attribute.Name, value))
                {
                    restored.Add(prefix + attribute.Name);
                }

                continue;
            }

            if (value is not JsonObject complex)
            {
                continue;
            }

            var attached = target[attribute.Name] as JsonObject;
            var parent = attached ?? [];
            RestoreAttributes(
                schemaId,
                attribute.SubAttributes.Where(child => !Writes(schemaId, attribute.Name + "." + child.Name)
                    && (child.Name != ScimAttributeNames.Ref || !ChangesValue(complex, parent))),
                complex,
                parent,
                prefix + attribute.Name + ".",
                restored);

            if (attached is null
                && parent.Count > 0)
            {
                target[attribute.Name] = parent;
            }
        }
    }

    /// <summary>
    ///     Gets whether a write changes the identifier of a reference, whose stored <c>$ref</c> then names another
    ///     resource and does not survive the change.
    /// </summary>
    internal static bool ChangesValue(
        JsonObject stored,
        JsonObject written
    ) => !JsonNode.DeepEquals(stored[ScimAttributeNames.Value], written[ScimAttributeNames.Value]);

    private bool RestoreMembers(
        JsonObject previous,
        JsonObject desired,
        JsonArray operations
    )
    {
        var current = desired[ScimAttributeNames.Members] as JsonArray;
        var missing = (previous[ScimAttributeNames.Members] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Where(member => _keepsMember(member) && current?.Any(item => IsSame(member, item)) != true)
            .Select(member => member.DeepClone())
            .ToArray();

        if (missing.Length == 0)
        {
            return false;
        }

        if (current is null)
        {
            current = [];
            desired[ScimAttributeNames.Members] = current;
        }

        var added = new JsonArray();
        foreach (var member in missing)
        {
            current.Add(member);
            added.Add(Named(member));
        }

        operations.Add(
            new JsonObject
            {
                [ScimMessageMembers.Op] = ScimPatchOperations.Add,
                [ScimMessageMembers.Path] = ScimAttributeNames.Members,
                [ScimMessageMembers.Value] = added,
            });

        return true;
    }

    /// <summary>
    ///     Copies a member without the type and reference that follow from its <c>value</c>; an event supplies them as
    ///     far as its recipient may see them.
    /// </summary>
    private static JsonNode Named(
        JsonNode member
    )
    {
        var copy = member.DeepClone();
        if (copy is JsonObject named
            && named[ScimAttributeNames.Value] is not null)
        {
            named.Remove(ScimAttributeNames.Type);
            named.Remove(ScimAttributeNames.Ref);
        }

        return copy;
    }

    private bool Writes(
        string schemaId,
        string path
    ) => _written?.Contains((schemaId, path)) == true;

    private static bool Set(
        JsonObject target,
        string name,
        JsonNode value
    )
    {
        if (JsonNode.DeepEquals(target[name], value))
        {
            return false;
        }

        target[name] = value.DeepClone();

        return true;
    }

    private static bool IsSame(
        JsonObject member,
        JsonNode? item
    ) => member[ScimAttributeNames.Value] is { } id
        ? JsonNode.DeepEquals(id, (item as JsonObject)?[ScimAttributeNames.Value])
        : JsonNode.DeepEquals(member, item);
}
