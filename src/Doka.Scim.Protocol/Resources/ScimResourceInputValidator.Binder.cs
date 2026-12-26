namespace Doka.Scim.Protocol.Resources;

public static partial class ScimResourceInputValidator
{
    private sealed partial class Binder
    {
        private readonly ScimReferenceComparison? _assignedReferences;

        private readonly bool _canonicalValues;
        private readonly Dictionary<string, ScimSchemaDefinition> _declared = new(StringComparer.Ordinal);
        private readonly Action<string, string>? _demandWrite;
        private readonly ScimFilterEvaluator _evaluator;
        private readonly Func<string, bool>? _hasProtectedValue;
        private readonly bool _hostDefault;
        private readonly bool _ignoreCreationPassword;
        private readonly bool _preserveServerFields;

        private readonly ScimResourceTypeDefinition _resourceType;

        private readonly ImmutableArray<ScimWriteOnlyInput>.Builder _secrets =
            ImmutableArray.CreateBuilder<ScimWriteOnlyInput>();

        private readonly bool _serverAssignment;
        private bool _ignoredPassword;

        public Binder(
            ScimResourceTypeDefinition resourceType,
            Func<string, bool>? hasProtectedValue = null,
            ScimFilterEvaluator? evaluator = null,
            Action<string, string>? demandWrite = null,
            bool preserveServerFields = false,
            ScimReferenceComparison? assignedReferences = null,
            bool serverAssignment = false,
            bool hostDefault = false,
            bool canonicalValues = false,
            bool ignoreCreationPassword = false
        )
        {
            _resourceType = resourceType;
            _canonicalValues = canonicalValues;
            _ignoreCreationPassword = ignoreCreationPassword;
            _hasProtectedValue = hasProtectedValue;
            _demandWrite = demandWrite;
            _preserveServerFields = preserveServerFields;
            _assignedReferences = assignedReferences;
            _serverAssignment = serverAssignment;
            _hostDefault = hostDefault;
            _evaluator = evaluator ?? new ScimFilterEvaluator();
        }

        internal JsonElement BindDefault(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition field,
            JsonElement source
        )
        {
            var value = BindValue(schema, field, source, Append("", field.Name), false);
            if (value is null
                || _secrets.Count > 0)
            {
                throw new ArgumentException("Expected a non-secret assigned default value.", nameof(source));
            }

            return JsonSerializer.SerializeToElement(value);
        }

        internal ScimResourceInput Bind(
            JsonElement root
        )
        {
            var schemas = ReadSchemas(root);
            var result = BindObject(
                _resourceType.BaseSchema,
                null,
                root,
                "",
                true,
                false,
                out _);

            result[ScimAttributeNames.Schemas] = CanonicalSchemas(schemas);
            foreach (var schema in _declared.Values)
            {
                if (schema != _resourceType.BaseSchema
                    && !result.ContainsKey(schema.Id))
                {
                    RequireMembers(schema.Attributes, [], Append("", schema.Id));
                }
            }

            return new ScimResourceInput(JsonSerializer.SerializeToElement(result), _secrets.ToImmutable())
            {
                IgnoredCreationPassword = _ignoredPassword,
            };
        }

        /// <summary>Writes each declared schema URN in its registered spelling.</summary>
        private JsonArray CanonicalSchemas(
            JsonElement schemas
        ) => new(
            schemas
                .EnumerateArray()
                .Select(item => (JsonNode?)JsonValue.Create(Canonical(item.GetString())))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        private string? Canonical(
            string? id
        ) => ScimUrnEquivalence.AreEquivalent(id, _resourceType.BaseSchema.Id)
            ? _resourceType.BaseSchema.Id
            : _resourceType.FindExtension(id)
                ?.Id
            ?? id;

        private JsonElement ReadSchemas(
            JsonElement root
        )
        {
            var schemas = default(JsonElement);
            foreach (var property in root.EnumerateObject())
            {
                if (ScimAttributeName.IsValid(property.Name)
                    && string.Equals(property.Name, ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase))
                {
                    if (schemas.ValueKind != JsonValueKind.Undefined)
                    {
                        throw ScimJsonInput.Duplicate();
                    }

                    schemas = property.Value;
                }
            }

            if (!TryBindDeclaredSchemas(schemas, _resourceType, _declared))
            {
                throw ScimJsonInput.Invalid();
            }

            return schemas;
        }

        private JsonObject BindObject(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition? parent,
            JsonElement source,
            string pointer,
            bool root,
            bool protectedValue,
            out bool primary
        )
        {
            primary = false;
            if (source.ValueKind != JsonValueKind.Object)
            {
                throw ScimJsonInput.Invalid();
            }

            var result = new JsonObject();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in source.EnumerateObject())
            {
                if (TryGetNamespace(schema, root, parent, property.Name, out var extension))
                {
                    RegisterOnce(seen, extension.Id);
                    result.Add(
                        extension.Id,
                        BindObject(
                            extension,
                            null,
                            property.Value,
                            Append(pointer, extension.Id),
                            false,
                            protectedValue,
                            out _));

                    continue;
                }

                if (!TryResolveMember(schema, parent, root, property.Name, out var attribute))
                {
                    SkipUnknownMember(property.Name, seen);
                    continue;
                }

                RegisterOnce(seen, attribute.Name);
                if (_ignoreCreationPassword
                    && root
                    && schema.Id == ScimIdentitySchemas.User.Id
                    && attribute.Name == ScimAttributeNames.Password)
                {
                    _ignoredPassword = true;

                    continue;
                }

                primary |= BindMember(
                    schema,
                    parent,
                    attribute,
                    property.Value,
                    pointer,
                    root,
                    protectedValue,
                    result);
            }

            RequireMembers(parent?.SubAttributes ?? schema.Attributes, seen, pointer);
            if (_canonicalValues
                && parent is not null
                && ScimPhoneNumber.IsPhoneNumbers(schema, parent))
            {
                ScimPhoneNumber.Canonicalize(result);
            }

            return result;
        }

        private bool TryResolveMember(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition? parent,
            bool root,
            string name,
            [NotNullWhen(true)] out ScimAttributeDefinition? attribute
        )
        {
            if (parent is not null)
            {
                return parent.TryGetSubAttribute(name, out attribute);
            }

            return root
                ? _resourceType.TryResolveAttribute(null, name, null, out attribute)
                : schema.TryGetAttribute(name, out attribute);
        }

        private void SkipUnknownMember(
            string name,
            HashSet<string> seen
        )
        {
            if (_serverAssignment)
            {
                throw InvalidServerValues();
            }

            // WHY: A client may send members this provider ignores; a configured default has no such
            // excuse, and dropping one would store a value the host never wrote.
            if (_hostDefault)
            {
                throw ScimJsonInput.Invalid();
            }

            // WHY: An unknown local attribute still has SCIM name semantics in this scope.
            if (ScimAttributeName.IsValid(name))
            {
                RegisterOnce(seen, name.ToUpperInvariant());
            }
        }

        /// <summary>Binds one recognized member into the result or the protected values.</summary>
        /// <returns>True when the member selects its multi-valued parent element as primary.</returns>
        private bool BindMember(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition? parent,
            ScimAttributeDefinition attribute,
            JsonElement source,
            string pointer,
            bool root,
            bool protectedValue,
            JsonObject result
        )
        {
            if (root && attribute.Name == ScimAttributeNames.Schemas)
            {
                return false;
            }

            if (attribute.Mutability == ScimMutability.ReadOnly
                && (!_preserveServerFields
                    || (root && attribute.Name is ScimAttributeNames.Id or ScimAttributeNames.Meta)))
            {
                if (_hostDefault)
                {
                    throw ScimJsonInput.Invalid();
                }

                // WHY: RFC 7643 section 3.1 and RFC 7644 section 3.5.1 say a provided read-only value SHALL be
                // ignored, so nothing inside it is judged, not even a member name repeated in another case.
                // https://www.rfc-editor.org/rfc/rfc7643#section-3.1
                // https://www.rfc-editor.org/rfc/rfc7644#section-3.5.1
                return false;
            }

            var childPointer = Append(pointer, attribute.Name);
            DemandCertificateWrite(schema, parent, attribute, childPointer);
            var isSecret = attribute.IsPrivateInput;
            var value = BindValue(schema, attribute, source, childPointer, protectedValue || isSecret);
            var primary = parent is { MultiValued: true }
                && source.ValueKind == JsonValueKind.True
                && attribute.Type == ScimAttributeType.Boolean
                && attribute.Name.Equals(ScimAttributeNames.Primary, StringComparison.OrdinalIgnoreCase);

            if (isSecret && !protectedValue)
            {
                _secrets.Add(new ScimWriteOnlyInput(childPointer, JsonSerializer.SerializeToElement(value)));
            }
            else
            {
                result.Add(attribute.Name, value);
            }

            return primary;
        }

        private void DemandCertificateWrite(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition? parent,
            ScimAttributeDefinition attribute,
            string childPointer
        )
        {
            if (_demandWrite is null
                || !ScimPrimitiveValue.IsCertificateAssignment(schema, attribute, childPointer))
            {
                return;
            }

            if (parent is null)
            {
                _demandWrite(schema.Id, attribute.Name);
            }
            else
            {
                _demandWrite(schema.Id, parent.Name);
                _demandWrite(schema.Id, parent.Name + "." + attribute.Name);
            }
        }

        private bool TryGetNamespace(
            ScimSchemaDefinition schema,
            bool root,
            ScimAttributeDefinition? parent,
            string name,
            [NotNullWhen(true)] out ScimSchemaDefinition? extension
        )
        {
            extension = null;
            if (root)
            {
                extension = _resourceType.FindExtensionObject(name);
                if (extension is not null
                    && !_declared.ContainsKey(extension.Id))
                {
                    throw ScimJsonInput.Invalid();
                }

                return extension is not null;
            }

            return parent is null && ScimDeviceSchemas.TryGetBlePairingMethod(schema, name, out extension);
        }

        private void RequireMembers(
            ImmutableArray<ScimAttributeDefinition> attributes,
            HashSet<string> seen,
            string pointer
        )
        {
            foreach (var attribute in attributes)
            {
                if (attribute.Required
                    && (_serverAssignment || attribute.Mutability != ScimMutability.ReadOnly)
                    && !seen.Contains(attribute.Name)
                    && !(attribute.IsPrivateInput
                        && _hasProtectedValue?.Invoke(Append(pointer, attribute.Name)) == true))
                {
                    throw ScimJsonInput.Invalid();
                }
            }
        }
    }
}
