namespace Doka.Scim.Protocol.Resources;

/// <summary>Removes members a write body carries for fields the caller can neither read nor write.</summary>
/// <remarks>
///     WHY: A hidden field does not exist for the caller, so a body that names it is treated like one that names an
///     undefined member: the member is dropped and reported, and a PATCH path that names it is invalid. Dropping it
///     before the binder runs keeps a replacement from treating the stored value as omitted, and keeps a value check
///     from revealing that the field exists.
/// </remarks>
internal static class ScimHiddenMembers
{
    /// <summary>
    ///     Returns the body without hidden members, or null when the body names none. Each dropped member is added
    ///     to <paramref name="hidden" /> by its attribute path.
    /// </summary>
    /// <exception cref="ScimProtocolException">A PATCH operation names a hidden field in its path.</exception>
    internal static byte[]? Strip(
        ScimResourceTypeDefinition type,
        string method,
        ReadOnlyMemory<byte> body,
        int maximumDepth,
        Func<string, string, bool> isHidden,
        Func<string, string, JsonNode?, bool>? isHiddenElement,
        List<string> hidden
    )
    {
        if (isHiddenElement is null
            && !HidesAny(type, isHidden))
        {
            return null;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(body.Span, documentOptions: new JsonDocumentOptions { MaxDepth = maximumDepth });
        }
        catch (JsonException)
        {
            // WHY: An unreadable body is left to the strict reader, which reports it with its own error.
            return null;
        }

        if (root is not JsonObject resource)
        {
            return null;
        }

        var before = hidden.Count;
        var walker = new Walker(type, isHidden, isHiddenElement, hidden);
        if (method == ScimHttpMethods.Patch)
        {
            walker.Patch(resource);
        }
        else
        {
            walker.Resource(resource, false);
        }

        return hidden.Count == before
            ? null
            : JsonSerializer.SerializeToUtf8Bytes(resource);
    }

    private static bool HidesAny(
        ScimResourceTypeDefinition type,
        Func<string, string, bool> isHidden
    ) => Hides(type.BaseSchema, isHidden) || type.Extensions.Any(extension => Hides(extension.Schema, isHidden));

    private static bool Hides(
        ScimSchemaDefinition schema,
        Func<string, string, bool> isHidden
    ) => schema.Attributes.Any(attribute => isHidden(schema.Id, attribute.Name)
        || attribute.SubAttributes.Any(child => isHidden(schema.Id, attribute.Name + "." + child.Name)));

    private sealed class Walker
    {
        private readonly List<string> _hidden;
        private readonly Func<string, string, bool> _isHidden;
        private readonly Func<string, string, JsonNode?, bool>? _isHiddenElement;
        private readonly ScimResourceTypeDefinition _type;

        internal Walker(
            ScimResourceTypeDefinition type,
            Func<string, string, bool> isHidden,
            Func<string, string, JsonNode?, bool>? isHiddenElement,
            List<string> hidden
        )
        {
            _type = type;
            _isHidden = isHidden;
            _isHiddenElement = isHiddenElement;
            _hidden = hidden;
        }

        internal void Patch(
            JsonObject request
        )
        {
            foreach (var (name, operations) in request)
            {
                if (!string.Equals(name, ScimMessageMembers.Operations, StringComparison.OrdinalIgnoreCase)
                    || operations is not JsonArray list)
                {
                    continue;
                }

                foreach (var operation in list.OfType<JsonObject>())
                {
                    Operation(operation);
                }
            }
        }

        internal void Resource(
            JsonObject resource,
            bool qualifiedKeys
        )
        {
            foreach (var (name, value) in resource.ToArray())
            {
                if (_type.Extensions.FirstOrDefault(candidate => string.Equals(
                        candidate.Schema.Id,
                        name,
                        StringComparison.OrdinalIgnoreCase)) is { } extension)
                {
                    if (value is JsonObject members)
                    {
                        Schema(extension.Schema, members);
                    }
                }
                else if (Resolve(name, qualifiedKeys) is var (schema, path, attribute)
                    && Visit(resource, name, schema, path, attribute, value))
                {
                    _hidden.Add(name);
                }
            }
        }

        private void Operation(
            JsonObject operation
        )
        {
            string? path = null;
            JsonNode? value = null;
            foreach (var (name, member) in operation)
            {
                if (string.Equals(name, ScimMessageMembers.Path, StringComparison.OrdinalIgnoreCase)
                    && member is JsonValue text
                    && text.TryGetValue(out string? assigned))
                {
                    path = assigned;
                }
                else if (string.Equals(name, ScimMessageMembers.Value, StringComparison.OrdinalIgnoreCase))
                {
                    value = member;
                }
            }

            if (path is null)
            {
                if (value is JsonObject members)
                {
                    Resource(members, true);
                }

                return;
            }

            var open = path.IndexOf('[', StringComparison.Ordinal);
            var close = path.LastIndexOf(']');
            var plain = open < 0
                ? path
                : path[..open]
                + (close >= 0
                    ? path[(close + 1)..]
                    : string.Empty);

            if (Resolve(plain, true) is not var (schema, field, attribute))
            {
                return;
            }

            var parent = field.Contains('.', StringComparison.Ordinal)
                ? field[..field.IndexOf('.', StringComparison.Ordinal)]
                : null;

            if (_isHidden(schema, field)
                || (parent is not null && _isHidden(schema, parent)))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidPath,
                    "The PATCH path is invalid for this resource type.");
            }

            if (value is not null)
            {
                Children(schema, field, attribute, value);
            }
        }

        private (string Schema, string Path, ScimAttributeDefinition Attribute)? Resolve(
            string name,
            bool qualifiedKeys
        )
        {
            if (!ScimFilterParser.TryParsePath(name, out var path)
                || (!qualifiedKeys && (path.Schema is not null || path.SubAttribute is not null))
                || path.ResolveSchema(_type) is not { } schema
                || !_type.TryResolveAttribute(path.Schema, path.Attribute, path.SubAttribute, out var attribute)
                || !_type.TryResolveAttribute(path.Schema, path.Attribute, null, out var top))
            {
                return null;
            }

            return (schema.Id, path.SubAttribute is null
                ? top.Name
                : top.Name + "." + attribute.Name, attribute);
        }

        private void Schema(
            ScimSchemaDefinition schema,
            JsonObject members
        )
        {
            foreach (var (name, value) in members.ToArray())
            {
                if (schema.TryGetAttribute(name, out var attribute)
                    && Visit(members, name, schema.Id, attribute.Name, attribute, value))
                {
                    _hidden.Add(schema.Id + ":" + attribute.Name);
                }
            }
        }

        /// <summary>Removes the member when its field is hidden, otherwise strips its hidden sub-attributes.</summary>
        /// <returns>Whether the member was removed.</returns>
        private bool Visit(
            JsonObject owner,
            string name,
            string schema,
            string path,
            ScimAttributeDefinition attribute,
            JsonNode? value
        )
        {
            if (_isHidden(schema, path))
            {
                owner.Remove(name);

                return true;
            }

            if (value is not null)
            {
                Children(schema, path, attribute, value);
            }

            return false;
        }

        private void Children(
            string schema,
            string path,
            ScimAttributeDefinition attribute,
            JsonNode value
        )
        {
            if (attribute.SubAttributes.IsEmpty)
            {
                return;
            }

            if (value is JsonArray elements
                && _isHiddenElement is { } isHiddenElement
                && ScimChannelElements.IsTyped(attribute))
            {
                for (var index = elements.Count - 1; index >= 0; index--)
                {
                    if (isHiddenElement(schema, path, elements[index]))
                    {
                        elements.RemoveAt(index);
                        _hidden.Add(path);
                    }
                }
            }

            var items = value switch
            {
                JsonArray list => list.OfType<JsonObject>(),
                JsonObject item => [item],
                _ => [],
            };

            foreach (var item in items)
            {
                foreach (var (name, _) in item.ToArray())
                {
                    if (attribute.TryGetSubAttribute(name, out var child)
                        && _isHidden(schema, path + "." + child.Name))
                    {
                        item.Remove(name);
                        _hidden.Add(path + "." + child.Name);
                    }
                }
            }
        }
    }
}
