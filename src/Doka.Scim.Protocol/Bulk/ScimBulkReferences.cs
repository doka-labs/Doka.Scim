namespace Doka.Scim.Protocol.Bulk;

internal sealed class ScimBulkReferences
{
    private readonly bool _acceptsEntraManager;
    private readonly JsonObject? _body;
    private readonly List<Action> _finishPaths = [];
    private readonly bool _ignoreReadOnly;
    private readonly int _maximumJsonDepth;
    private readonly JsonElement? _original;
    private readonly List<Slot> _slots = [];
    private readonly ScimResourceTypeDefinition _type;

    internal ScimBulkReferences(
        ScimResourceTypeDefinition type,
        string method,
        JsonElement? data,
        ScimFilterLimits limits,
        int maximumJsonDepth,
        ScimCompatibilityProfile profile
    )
    {
        _type = type;
        _acceptsEntraManager = method == ScimHttpMethods.Patch && profile == ScimCompatibilityProfile.Entra;
        _ignoreReadOnly = method is ScimHttpMethods.Post or ScimHttpMethods.Put;
        _original = data;
        _maximumJsonDepth = maximumJsonDepth;
        if (data is null)
        {
            return;
        }

        _body = JsonObject.Create(data.Value)
            ?? throw new InvalidOperationException("Validated Bulk data is an object.");

        if (method == ScimHttpMethods.Patch)
        {
            if (Property(_body, ScimMessageMembers.Operations) is JsonArray operations)
            {
                foreach (var item in operations.OfType<JsonObject>())
                {
                    var value = Property(item, ScimMessageMembers.Value);
                    if (Property(item, ScimMessageMembers.Path) is JsonValue name
                        && name.TryGetValue<string>(out var text))
                    {
                        var path = ScimPatchPathResolver.Resolve(
                            _acceptsEntraManager
                                ? ScimEntraManagerForm.Qualify(text, type)
                                : text,
                            type,
                            limits,
                            true,
                            static (field, literal) => IsResourceReference(field)
                                && literal.ValueKind == JsonValueKind.String
                                && IsSurrogate(literal.GetRequiredString()));

                        if (path.Selector is { } selector)
                        {
                            VisitSelector(text, path, selector, replacement => name.ReplaceWith(replacement));
                        }

                        if (value is not null)
                        {
                            VisitPatchValue(value, path);
                        }
                    }
                    else if (value is JsonObject root)
                    {
                        VisitResource(root, null, limits);
                    }
                }
            }
        }
        else
        {
            VisitResource(_body, null);
        }
    }

    internal IEnumerable<string> Dependencies => _slots.Select(slot => slot.Id);

    internal JsonElement? Resolve(
        IReadOnlyDictionary<string, ScimBulkTarget> created
    )
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _slots.Count; index++)
        {
            var slot = _slots[index];
            var target = created[slot.Id];
            slot.Set(
                slot.UseLocation
                    ? target.Location
                    : target.ResourceId);
        }

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _finishPaths.Count; index++)
        {
            _finishPaths[index]();
        }

        if (_body is null
            || _slots.Count == 0)
        {
            return _original;
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { MaxDepth = _maximumJsonDepth }))
        {
            _body.WriteTo(writer);
        }

        using var document = JsonDocument.Parse(
            buffer.WrittenMemory,
            new JsonDocumentOptions { MaxDepth = _maximumJsonDepth });

        return document.RootElement.Clone();
    }

    private void VisitPatchValue(
        JsonNode value,
        ScimPatchPath path
    ) => Visit(
        value,
        path.Child ?? path.Parent,
        path.Child is null
            ? null
            : path.Parent,
        path.SchemaId,
        value.ReplaceWith);

    private void VisitResource(
        JsonObject item,
        string? schema,
        ScimFilterLimits? patchLimits = null
    )
    {
        foreach (var (name, value) in item)
        {
            if (value is null)
            {
                continue;
            }

            if (_type.TryResolveAttribute(schema, name, null, out var attr))
            {
                Visit(value, attr, null, schema ?? _type.BaseSchema.Id, replacement => item[name] = replacement);
            }
            else if (schema is null
                && value is JsonObject children
                && _type.FindExtensionObject(name) is { } extension)
            {
                VisitResource(children, extension.Id, patchLimits);
            }
            else if (patchLimits is not null
                && (name.Contains(':') || name.Contains('.'))
                && ScimPatchPathResolver.FindAssignmentPath(
                    schema is null
                        ? name
                        : schema + ":" + name,
                    _type,
                    patchLimits) is { } path)
            {
                VisitPatchValue(value, path);
            }
        }
    }

    private void Visit(
        JsonNode node,
        ScimAttributeDefinition attr,
        ScimAttributeDefinition? parent,
        string schema,
        Action<string> replace
    )
    {
        if (_ignoreReadOnly && attr.Mutability == ScimMutability.ReadOnly)
        {
            return;
        }

        if (node is JsonArray list)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is { } item)
                {
                    var index = i;
                    Visit(item, attr, parent, schema, replacement => list[index] = replacement);
                }
            }
        }
        else if (node is JsonObject obj
            && attr.Type == ScimAttributeType.Complex)
        {
            foreach (var (name, childNode) in obj)
            {
                if (childNode is not null
                    && attr.TryGetSubAttribute(name, out var child))
                {
                    Visit(childNode, child, attr, schema, replacement => obj[name] = replacement);
                }
            }
        }
        else if (node is JsonValue value
            && value.TryGetValue<string>(out var text)
            && IsSurrogate(text))
        {
            Record(text, attr, parent, schema, replace);
        }
    }

    private void Record(
        string text,
        ScimAttributeDefinition attr,
        ScimAttributeDefinition? parent,
        string schema,
        Action<string> replace
    )
    {
        var reference = IsResourceReference(attr);
        var entraManager = _acceptsEntraManager
            && parent is null
            && schema == ScimIdentitySchemas.EnterpriseUser.Id
            && attr.Name == ScimAttributeNames.Manager;

        var identifier = attr.Name == ScimAttributeNames.Value
            && ((schema == ScimIdentitySchemas.Group.Id && parent?.Name == ScimAttributeNames.Members)
                || (schema == ScimIdentitySchemas.EnterpriseUser.Id && parent?.Name == ScimAttributeNames.Manager)
                || (schema == ScimSchemaUris.EndpointApplications && parent?.Name == ScimAttributeNames.Applications)
                || (schema == ScimIdentitySchemas.User.Id && parent?.Name == ScimAttributeNames.Groups));

        if (reference
            || identifier
            || entraManager)
        {
            _slots.Add(new Slot(text[7..], reference, replace));
        }
    }

    private void VisitSelector(
        string text,
        ScimPatchPath path,
        ScimFilter selector,
        Action<string> setPath
    )
    {
        var traversal = new Stack<(ScimFilter Filter, ScimAttributeDefinition Target)>();
        var replaced = new SortedDictionary<int, (int Length, string Text)>();
        traversal.Push((selector, path.SelectedList));
        var scan = 0;
        while (traversal.TryPop(out var part))
        {
            switch (part.Filter)
            {
                case ScimLogicalFilter logic:
                    traversal.Push((logic.Right, part.Target));
                    traversal.Push((logic.Left, part.Target));
                    break;
                case ScimNegatedFilter negation:
                    traversal.Push((negation.Operand, part.Target));
                    break;
                case ScimValuePathFilter nested:
                    var sub = ScimFilterBinder.ResolveSelectorField(nested.Path, part.Target, path.SchemaId, out _);
                    traversal.Push((nested.Predicate, sub));
                    break;
                case ScimAttributeFilter { Literal.ValueKind: JsonValueKind.String } test:
                    var spelling = test.Literal.GetRawText();
                    var start = text.IndexOf(spelling, scan, StringComparison.Ordinal);
                    if (start < 0)
                    {
                        throw ScimBulkRequest.Invalid();
                    }

                    scan = start + spelling.Length;
                    var literal = test.Literal.GetRequiredString();
                    if (IsSurrogate(literal))
                    {
                        // WHY: The callback captures only locals of this block, so a closure exists per surrogate
                        // literal instead of per visited filter node.
                        var position = start;
                        var length = spelling.Length;
                        var child = ScimFilterBinder.ResolveSelectorField(
                            test.Path,
                            part.Target,
                            path.SchemaId,
                            out var parent);

                        Record(
                            literal,
                            child,
                            parent,
                            path.SchemaId,
                            value => replaced[position] = (length, JsonSerializer.Serialize(value)));
                    }

                    break;
            }
        }

        _finishPaths.Add(() =>
        {
            if (replaced.Count == 0)
            {
                return;
            }

            var builder = new StringBuilder(text.Length);
            var position = 0;
            foreach (var pair in replaced)
            {
                builder
                    .Append(text, position, pair.Key - position)
                    .Append(pair.Value.Text);

                position = pair.Key + pair.Value.Length;
            }

            builder.Append(text, position, text.Length - position);
            setPath(builder.ToString());
        });
    }

    private static bool IsResourceReference(
        ScimAttributeDefinition field
    ) => field.Type == ScimAttributeType.Reference
        && field.ReferenceTypes.Any(type => type is not (ScimReferenceTypes.External or ScimReferenceTypes.Uri));

    internal static bool IsSurrogate(
        string value
    ) => value.StartsWith("bulkId:", StringComparison.Ordinal);

    private static JsonNode? Property(
        JsonObject obj,
        string name
    ) => obj.FirstOrDefault(x => x.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
        .Value;

    private readonly record struct Slot(
        string Id,
        bool UseLocation,
        Action<string> Set
    );
}
