namespace Doka.Scim.Protocol.Resources;

public static partial class ScimResourceInputValidator
{
    /// <summary>
    ///     Writes authoritative read-only values into one submitted body and extracts its protected values.
    /// </summary>
    /// <remarks>
    ///     WHY: A readonly struct: the state only reaches directly called members and no delegate captures it, so it
    ///     stays off the heap as the former local functions did.
    /// </remarks>
    private readonly struct ServerValueWriter
    {
        private readonly IReadOnlyDictionary<string, JsonElement> _assignments;
        private readonly Binder _binder;
        private readonly JsonObject _body;
        private readonly bool _fillMissingOnly;
        private readonly Func<string, bool> _hasProtectedValue;
        private readonly HashSet<string> _newContainers;
        private readonly IReadOnlySet<string>? _newOwnerPaths;
        private readonly ImmutableArray<ScimWriteOnlyInput>.Builder _secrets;
        private readonly ScimResourceTypeDefinition _type;

        internal ServerValueWriter(
            ScimResourceTypeDefinition type,
            JsonObject body,
            Binder binder,
            IReadOnlyDictionary<string, JsonElement> assignments,
            Func<string, bool> hasProtectedValue,
            bool fillMissingOnly,
            IReadOnlySet<string>? newOwnerPaths
        )
        {
            _type = type;
            _body = body;
            _binder = binder;
            _assignments = assignments;
            _hasProtectedValue = hasProtectedValue;
            _fillMissingOnly = fillMissingOnly;
            _newOwnerPaths = newOwnerPaths;
            _secrets = ImmutableArray.CreateBuilder<ScimWriteOnlyInput>();
            _newContainers = new HashSet<string>(StringComparer.Ordinal);
        }

        internal void Assign(
            string pointer,
            JsonElement value
        )
        {
            var segments = pointer.Split('/');
            if (segments.Length < 2
                || segments[0].Length != 0)
            {
                throw InvalidServerValues();
            }

            if (!TryEnterSchema(segments, out var owner, out var schema, out var extension, out var index))
            {
                return;
            }

            var rootName = segments[index++];
            if (!IsCustomSchema(schema)
                || (ScimCoreAttributes.Common.TryGet(rootName, out _) && !extension)
                || !schema.TryGetAttribute(rootName, out var field)
                || rootName != field.Name)
            {
                throw InvalidServerValues();
            }

            var newParent = false;
            if (!TryDescend(segments, ref index, ref owner, ref field, ref newParent))
            {
                return;
            }

            if (field.Mutability != ScimMutability.ReadOnly)
            {
                throw InvalidServerValues();
            }

            if (KeepsCurrentValue(owner, field, pointer, newParent))
            {
                return;
            }

            if (value.ValueKind == JsonValueKind.Undefined)
            {
                throw InvalidServerValues();
            }

            try
            {
                owner[field.Name] = _binder.BindValue(schema, field, value, pointer, true);
            }
            catch (ScimProtocolException)
            {
                throw InvalidServerValues();
            }
        }

        internal ScimResourceInput Finish()
        {
            if (IsCustomSchema(_type.BaseSchema))
            {
                Extract(_body, _type.BaseSchema.Attributes, "");
            }

            foreach (var item in _type.Extensions)
            {
                if (IsCustomSchema(item.Schema)
                    && _body[item.Schema.Id] is JsonObject container)
                {
                    Extract(container, item.Schema.Attributes, "/" + EscapeServerSegment(item.Schema.Id));
                }
            }

            var state = JsonSerializer.SerializeToElement(_body);

            return new ScimResourceInput(state, _secrets.ToImmutable());
        }

        /// <summary>Selects the owner object and schema that the first pointer segment names.</summary>
        /// <returns>False when a fill-only pass skips an undeclared extension.</returns>
        private bool TryEnterSchema(
            string[] segments,
            out JsonObject owner,
            out ScimSchemaDefinition schema,
            out bool extension,
            out int index
        )
        {
            owner = _body;
            schema = _type.BaseSchema;
            index = 1;
            var namespaceId = segments[index]
                .Replace("~1", "/", StringComparison.Ordinal)
                .Replace("~0", "~", StringComparison.Ordinal);

            var declared = _type.Extensions.FirstOrDefault(item => item.Schema.Id == namespaceId);
            extension = declared is not null;
            if (declared is null)
            {
                return true;
            }

            if (EscapeServerSegment(declared.Schema.Id) != segments[index]
                || ++index == segments.Length)
            {
                throw InvalidServerValues();
            }

            schema = declared.Schema;
            var id = schema.Id;
            var schemas = _body[ScimAttributeNames.Schemas]
                    ?.AsArray()
                ?? throw new InvalidOperationException("A bound resource declares its schemas.");

            if (schemas.All(node => node?.GetValue<string>() != id))
            {
                if (_fillMissingOnly)
                {
                    return false;
                }

                schemas.Add(id);
            }

            owner = (_body[id] ??= new JsonObject()).AsObject();

            return true;
        }

        /// <summary>Walks the remaining pointer segments down to the assigned field.</summary>
        /// <returns>False when a fill-only pass keeps the current parent.</returns>
        private bool TryDescend(
            string[] segments,
            ref int index,
            ref JsonObject owner,
            ref ScimAttributeDefinition field,
            ref bool newParent
        )
        {
            while (index < segments.Length)
            {
                var parentPointer = string.Join('/', segments, 0, index);
                newParent |= _newContainers.Contains(parentPointer);
                if (_fillMissingOnly
                    && !newParent
                    && field.Mutability == ScimMutability.ReadOnly
                    && (owner[field.Name] is not null and not JsonArray { Count: 0 }
                        || (field.RequiresProtectedStorage && _hasProtectedValue(parentPointer))))
                {
                    return false;
                }

                if (field.Type != ScimAttributeType.Complex
                    || (field.RequiresProtectedStorage
                        && field.Mutability != ScimMutability.ReadOnly
                        && owner[field.Name] is null)
                    || (field.Mutability == ScimMutability.ReadOnly && _assignments.ContainsKey(parentPointer)))
                {
                    throw InvalidServerValues();
                }

                if (!TryEnterOwner(segments, ref index, ref owner, field, parentPointer, ref newParent))
                {
                    return false;
                }

                var name = segments[index++];
                if (!field.TryGetSubAttribute(name, out var child)
                    || child.Name != name)
                {
                    throw InvalidServerValues();
                }

                field = child;
            }

            return true;
        }

        /// <summary>Selects the complex value of the field as the next owner, creating it where a fill may.</summary>
        /// <returns>False when a fill-only pass keeps an absent parent absent.</returns>
        private bool TryEnterOwner(
            string[] segments,
            ref int index,
            ref JsonObject owner,
            ScimAttributeDefinition field,
            string parentPointer,
            ref bool newParent
        )
        {
            if (field.MultiValued)
            {
                if (!ScimJsonInput.TryParseArrayIndex(segments[index++], out var position)
                    || index == segments.Length
                    || owner[field.Name] is not JsonArray list
                    || position >= list.Count
                    || list[position] is not JsonObject item)
                {
                    throw InvalidServerValues();
                }

                owner = item;

                return true;
            }

            if (owner[field.Name] is null && _fillMissingOnly)
            {
                if (field.Mutability != ScimMutability.ReadOnly
                    || !(field.Required || _newOwnerPaths?.Contains(parentPointer) == true))
                {
                    return false;
                }

                newParent = true;
                _newContainers.Add(parentPointer);
            }

            owner = (owner[field.Name] ??= new JsonObject()).AsObject();

            return true;
        }

        private bool KeepsCurrentValue(
            JsonObject owner,
            ScimAttributeDefinition field,
            string pointer,
            bool newParent
        )
        {
            if (!_fillMissingOnly)
            {
                return false;
            }

            if (owner[field.Name] is not null and not JsonArray { Count: 0 }
                || (field.RequiresProtectedStorage && _hasProtectedValue(pointer)))
            {
                return true;
            }

            return !newParent && !field.Required && _newOwnerPaths is not null && !_newOwnerPaths.Contains(pointer);
        }

        private void Extract(
            JsonObject owner,
            ImmutableArray<ScimAttributeDefinition> fields,
            string prefix
        )
        {
            foreach (var field in fields)
            {
                if (owner[field.Name] is not { } node)
                {
                    continue;
                }

                var pointer = prefix + "/" + field.Name;
                if (field.Returned == ScimReturned.Never
                    || field.Mutability == ScimMutability.WriteOnly)
                {
                    _secrets.Add(new ScimWriteOnlyInput(pointer, JsonSerializer.SerializeToElement(node)));
                    owner.Remove(field.Name);
                }
                else if (field is { Type: ScimAttributeType.Complex, RequiresProtectedStorage: false })
                {
                    ExtractNested(node, field, pointer);
                }
            }
        }

        private void ExtractNested(
            JsonNode node,
            ScimAttributeDefinition field,
            string pointer
        )
        {
            if (node is JsonObject obj)
            {
                Extract(obj, field.SubAttributes, pointer);
            }
            else if (node is JsonArray array)
            {
                for (var index = 0; index < array.Count; index++)
                {
                    if (array[index] is JsonObject entry)
                    {
                        Extract(
                            entry,
                            field.SubAttributes,
                            pointer + "/" + index.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
        }
    }
}
