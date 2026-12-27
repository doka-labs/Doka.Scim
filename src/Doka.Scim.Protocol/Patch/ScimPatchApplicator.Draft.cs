namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        private readonly Func<string, string, bool>? _canReadSelectorField;
        private readonly Func<string, string, bool>? _canWritePrivateField;
        private readonly bool _enclosedPrivateObject;
        private readonly ScimFilterEvaluator _evaluator;
        private readonly Func<string, bool>? _hasStoredWriteOnlyValue;

        private readonly ImmutableArray<ScimWriteOnlyInput>.Builder _protected =
            ImmutableArray.CreateBuilder<ScimWriteOnlyInput>();

        private readonly Func<JsonElement, string?>? _resolveGroupMemberId;
        private readonly ScimResourceTypeDefinition _resource;

        private readonly List<JsonObject> _secretOwners = [];
        private readonly Func<string, bool?>? _storedPrimary;
        private readonly Func<string, JsonElement?>? _storedPrivateObject;
        private ScimPatchOwners? _owners;

        private Dictionary<string, (ScimPrivateFieldPath Field, JsonObject Owner, JsonElement Value, int?[]? Retained)>?
            _pendingPrivateObjects;

        private Dictionary<JsonObject, bool>? _primaryOverrides;
        private JsonObject? _root;

        public Draft(
            ScimResourceTypeDefinition resource,
            ScimFilterEvaluator evaluator,
            Func<string, bool>? hasStoredWriteOnlyValue,
            Func<JsonElement, string?>? resolveGroupMemberId,
            Func<string, string, bool>? canWritePrivateField,
            Func<string, bool?>? storedPrimary,
            Func<string, JsonElement?>? storedPrivateObject,
            Func<string, string, bool>? canReadSelectorField,
            bool enclosedPrivateObject = false
        )
        {
            _resource = resource;
            _evaluator = evaluator;
            _hasStoredWriteOnlyValue = hasStoredWriteOnlyValue;
            _resolveGroupMemberId = resolveGroupMemberId;
            _canWritePrivateField = canWritePrivateField;
            _storedPrimary = storedPrimary;
            _storedPrivateObject = storedPrivateObject;
            _canReadSelectorField = canReadSelectorField;
            _enclosedPrivateObject = enclosedPrivateObject;
        }

        /// <summary>Gets the resource that <see cref="Initialize" /> loaded; isolated drafts never read it.</summary>
        private JsonObject Root => _root ?? throw new InvalidOperationException("The patch draft holds no resource.");

        internal void Initialize(
            JsonElement current,
            ImmutableArray<ScimPatchOperation> operations
        )
        {
            RejectWriteOnlySnapshot(current, _resource.BaseSchema, null);
            _root = current.Deserialize<JsonObject>()
                ?? throw new InvalidOperationException("Expected a resource object.");

            if (ScimPatchOwners.RequiresTracking(_resource)
                || (_canWritePrivateField is not null
                    && operations.Any(operation => operation.Assignments.Any(assignment => assignment.Path.Parent is
                        { MultiValued: true, Type: ScimAttributeType.Complex })))
                || (_resource.BaseSchema.Id == ScimDeviceSchemas.Device.Id
                    && Root.ContainsKey(ScimSchemaUris.EndpointApplications)))
            {
                _owners = new ScimPatchOwners(Root);
            }
        }

        internal JsonElement ApplyOperation(
            ScimPatchOperation operation
        )
        {
            var previousSchemas = operation.Assignments.Any(assignment
                => assignment.Path.SchemaId == _resource.BaseSchema.Id
                && assignment.Path.Parent.Name == ScimAttributeNames.Schemas)
                ? Root[ScimAttributeNames.Schemas]
                    ?.AsArray()
                    .Select(entry => (entry ?? throw new InvalidOperationException("A schema URI is null."))
                        .GetValue<string>())
                    .ToArray()
                : null;

            var previousMethods = SelectionBefore(operation);
            foreach (var assignment in operation.Assignments)
            {
                ApplyAssignment(operation, assignment);
            }

            if (_pendingPrivateObjects is not null)
            {
                foreach (var (location, item) in _pendingPrivateObjects)
                {
                    var merged = ScimResourceInputValidator.BindMergedPrivateValue(
                        _resource,
                        item.Field,
                        item.Value,
                        _evaluator);

                    if (_owners is not null)
                    {
                        _secretOwners.Add(item.Owner);
                    }

                    _protected.Add(
                        new ScimWriteOnlyInput(
                            location,
                            merged,
                            mergedPrivateObject: true,
                            retainedListOwners: item.Retained));
                }

                _pendingPrivateObjects.Clear();
            }

            if (previousSchemas is not null)
            {
                RemoveWithdrawnEmptyExtensions(previousSchemas);
            }

            if (previousMethods is not null)
            {
                EndDeselectedMethods(operation, previousMethods);
            }

            _owners?.Refresh(Root);
            var result = JsonSerializer.SerializeToElement(Root);
            ScimResourceInputValidator.ValidatePatchedState(result, _resource, HasProtectedValue, _evaluator);

            return result;
        }

        internal ScimPatchResult Finish(
            JsonElement current,
            JsonElement result
        )
        {
            var changes = _protected.ToImmutable();
            if (_owners is not null)
            {
                changes = changes
                    .Select((item, index) => _owners.Current(_secretOwners[index], item.Path) is { } path
                        ? new ScimWriteOnlyInput(
                            path,
                            item.GetValue(),
                            item.AddsValue,
                            item.MergedPrivateObject,
                            item.RetainedListOwners)
                        : null)
                    .OfType<ScimWriteOnlyInput>()

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToImmutableArray();
            }

            return new ScimPatchResult(
                result,
                _protected.Count > 0 || !JsonElement.DeepEquals(current, result),
                changes,
                _owners?.SurvivingParents())
            {
                Sent = Sent,
                Removed = Removed,
            };
        }

        private bool HasProtectedValue(
            string path
        )
        {
            var owner = _owners?.Owner(path);
            for (var i = _protected.Count - 1; i >= 0; i--)
            {
                var assigned = _protected[i];
                if (_owners is null
                    ? assigned.Path == path
                    : owner is not null
                    && ReferenceEquals(owner, _secretOwners[i])
                    && _owners.Current(owner, assigned.Path) == path)
                {
                    return _protected[i]
                            .GetValue()
                            .ValueKind
                        != JsonValueKind.Null;
                }
            }

            var initial = InitialPointer(owner, path);
            if (initial is null)
            {
                return false;
            }

            if (_hasStoredWriteOnlyValue is not null)
            {
                return _hasStoredWriteOnlyValue(initial);
            }

            if (_storedPrivateObject is not null)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The protected field presence is unavailable.");
            }

            return false;
        }

        private string? InitialPointer(
            JsonObject? owner,
            string pointer
        )
        {
            if (_owners is null)
            {
                return pointer;
            }

            return owner is null
                ? null
                : _owners.Original(owner, pointer);
        }

        private bool IsSeparate(
            ScimAttributeDefinition field
        ) => !_enclosedPrivateObject && field.IsPrivateInput;

        private void RejectWriteOnlySnapshot(
            JsonElement value,
            ScimSchemaDefinition schema,
            ScimAttributeDefinition? parent
        )
        {
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    RejectWriteOnlySnapshot(item, schema, parent);
                }

                return;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var member in value.EnumerateObject())
            {
                if (parent is null)
                {
                    var extension = _resource.FindExtensionObject(member.Name);
                    if (extension is not null)
                    {
                        RejectWriteOnlySnapshot(member.Value, extension, null);
                        continue;
                    }
                }

                var known = parent is null
                    ? schema.TryGetAttribute(member.Name, out var field)
                    : parent.TryGetSubAttribute(member.Name, out field);

                if (known && field is not null)
                {
                    if (field.IsPrivateInput)
                    {
                        throw new InvalidOperationException("The resource store must segregate write-only values.");
                    }

                    if (field.Type == ScimAttributeType.Complex)
                    {
                        RejectWriteOnlySnapshot(member.Value, schema, field);
                    }
                }
            }
        }

        private JsonObject AddExtension(
            string schemaId
        )
        {
            if (Root[ScimAttributeNames.Schemas] is not JsonArray schemas)
            {
                throw InvalidValue();
            }

            if (schemas.All(entry => entry?.GetValue<string>() != schemaId))
            {
                schemas.Add(schemaId);
            }

            var container = new JsonObject();
            Root[schemaId] = container;

            return container;
        }

        private void RemoveWithdrawnEmptyExtensions(
            string[] previousSchemas
        )
        {
            if (Root[ScimAttributeNames.Schemas] is not JsonArray declarations)
            {
                return;
            }

            var declared = declarations
                .OfType<JsonValue>()
                .Select(node => node.TryGetValue<string>(out var id)
                    ? id
                    : null)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var id in previousSchemas)
            {
                if (declared.Contains(id)
                    || _resource.FindExtension(id) is not { } schema
                    || Root[id] is JsonObject { Count: > 0 })
                {
                    continue;
                }

                // WHY: A redacted credential can be the only assigned value in the extension.
                foreach (var field in schema.Attributes.Where(field => field.RequiresProtectedStorage))
                {
                    var path = "/" + ScimJsonPointer.Escape(id) + "/" + ScimJsonPointer.Escape(field.Name);
                    var assigned = Root[id] is null && _owners is not null
                        ? _hasStoredWriteOnlyValue?.Invoke(path) == true
                        : HasProtectedValue(path);

                    if (assigned)
                    {
                        throw InvalidValue();
                    }
                }

                Root.Remove(id);
            }
        }

        private static void AssertWritable(
            ScimAttributeDefinition field
        )
        {
            if (field.Mutability == ScimMutability.ReadOnly)
            {
                throw Mutability();
            }
        }

        private static ScimProtocolException Mutability() => new(
            ScimHttpStatusCodes.BadRequest,
            ScimErrorKeywords.Mutability,
            "The operation cannot modify the selected attribute.");

        private static ScimProtocolException NoTarget() => new(
            ScimHttpStatusCodes.BadRequest,
            ScimErrorKeywords.NoTarget,
            "No current value matches the PATCH selector.");

        private static ScimProtocolException InvalidValue() => ScimJsonInput.Invalid();
    }
}
