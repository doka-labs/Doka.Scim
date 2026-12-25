namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        private void ApplyPrivateContainer(
            JsonObject? container,
            string pointer,
            ScimPatchPath path,
            ScimPatchAction action,
            JsonElement value,
            ScimAttributeDefinition? selectedChildList = null,
            bool immutableOwner = false
        )
        {
            var parent = selectedChildList ?? path.Parent;
            var child = selectedChildList is null
                ? path.Child
                : null;

            var remove = action == ScimPatchAction.Remove;
            var clear = remove || value.ValueKind == JsonValueKind.Null;
            var location = pointer + "/" + ScimJsonPointer.Escape(parent.Name);
            var field = ScimPrivateFieldPath.Bind(_resource, location);
            var submitted = remove
                ? JsonSerializer.SerializeToElement<object?>(null)
                : value;

            AuthorizePrivateContainer(field, child, path, submitted);
            if (selectedChildList is not null
                && container is null)
            {
                if (remove)
                {
                    return;
                }

                throw NoTarget();
            }

            var previous = PrivateValue(location, field, container);
            if (clear
                && previous is null
                && path.Selector is null
                && child is not null
                && !child.Required)
            {
                return;
            }

            var holder = new JsonObject();
            if (previous is { } saved)
            {
                holder[parent.Name] = saved.Deserialize<JsonNode>();
            }

            var originalOwners = parent.MultiValued
                ? OriginalOwners(parent, holder[parent.Name])
                : null;

            ApplyIsolated(
                holder,
                parent,
                child,
                path,
                action,
                submitted,
                pointer,
                immutableOwner);

            var candidate = JsonSerializer.SerializeToElement(holder[parent.Name]);
            var retained = RetainedOwners(originalOwners, holder[parent.Name]);
            if (_canWritePrivateField is not null)
            {
                field.AuthorizeChanges(_canWritePrivateField, previous ?? default, candidate, _evaluator, retained);
            }

            ChainRetainedOwners(location, retained);
            if (container is null
                && candidate.ValueKind == JsonValueKind.Null
                && previous is null)
            {
                return;
            }

            container ??= AddExtension(path.SchemaId);
            (_pendingPrivateObjects ??=
                new Dictionary<string, (ScimPrivateFieldPath Field, JsonObject Owner, JsonElement Value, int?[]?
                    Retained)>(StringComparer.Ordinal))[location] = (field, container, candidate, retained);
        }

        private void AuthorizePrivateContainer(
            ScimPrivateFieldPath field,
            ScimAttributeDefinition? child,
            ScimPatchPath path,
            JsonElement submitted
        )
        {
            if (_canWritePrivateField is not null)
            {
                if (child is { } submittedChild)
                {
                    var named = new JsonObject { [submittedChild.Name] = JsonValue.Create(submitted) };
                    field.Authorize(_canWritePrivateField, JsonSerializer.SerializeToElement(named));
                }
                else
                {
                    field.Authorize(_canWritePrivateField, submitted);
                }
            }

            if (path.Selector is null)
            {
                return;
            }

            if (_canReadSelectorField is null)
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Attribute access denied.");
            }

            ScimPatchSelectorAuthorization.Validate(_canReadSelectorField, path);
        }

        private static Dictionary<JsonObject, int>? OriginalOwners(
            ScimAttributeDefinition parent,
            JsonNode? saved
        )
        {
            if (parent.Type != ScimAttributeType.Complex
                || saved is not JsonArray prior)
            {
                return null;
            }

            var owners = new Dictionary<JsonObject, int>(ReferenceEqualityComparer.Instance);
            for (var index = 0; index < prior.Count; index++)
            {
                if (prior[index] is JsonObject entry)
                {
                    owners.Add(entry, index);
                }
            }

            return owners;
        }

        private void ApplyIsolated(
            JsonObject holder,
            ScimAttributeDefinition parent,
            ScimAttributeDefinition? child,
            ScimPatchPath path,
            ScimPatchAction action,
            JsonElement submitted,
            string pointer,
            bool immutableOwner
        )
        {
            var isolated = new Draft(
                _resource,
                _evaluator,
                null,
                _resolveGroupMemberId,
                null,
                null,
                null,
                null,
                enclosedPrivateObject: true);

            if (parent.MultiValued)
            {
                isolated.ApplyList(
                    holder,
                    parent,
                    child,
                    path,
                    action,
                    submitted,
                    pointer,
                    immutableOwner);
            }
            else if (child is { } part)
            {
                var location = pointer + "/" + ScimJsonPointer.Escape(parent.Name);
                var existing = holder[parent.Name] as JsonObject;
                var immutableRecord = existing is not null && parent.Mutability == ScimMutability.Immutable;
                if (existing is null)
                {
                    if (path.SelectsChildElements
                        && action != ScimPatchAction.Remove)
                    {
                        throw NoTarget();
                    }

                    existing = new JsonObject();
                    holder[parent.Name] = existing;
                }

                if (path.SelectsChildElements)
                {
                    isolated.ApplyList(
                        existing,
                        part,
                        null,
                        path,
                        action,
                        submitted,
                        location,
                        immutableRecord);
                }
                else
                {
                    isolated.ApplyField(
                        path.SchemaId,
                        existing,
                        part,
                        action,
                        submitted,
                        location,
                        immutableRecord);
                }
            }
            else
            {
                isolated.ApplyField(path.SchemaId, holder, parent, action, submitted, pointer);
            }
        }

        private static int?[]? RetainedOwners(
            Dictionary<JsonObject, int>? originalOwners,
            JsonNode? candidate
        )
        {
            if (originalOwners is null
                || candidate is not JsonArray updated)
            {
                return null;
            }

            var retained = new int?[updated.Count];
            for (var index = 0; index < updated.Count; index++)
            {
                if (updated[index] is JsonObject entry
                    && originalOwners.TryGetValue(entry, out var original))
                {
                    retained[index] = original;
                }
            }

            return retained;
        }

        private void ChainRetainedOwners(
            string location,
            int?[]? retained
        )
        {
            if (retained is null
                || _pendingPrivateObjects is null
                || !_pendingPrivateObjects.TryGetValue(location, out var priorUpdate)
                || priorUpdate.Retained is not { } priorOwners)
            {
                return;
            }

            for (var index = 0; index < retained.Length; index++)
            {
                if (retained[index] is { } previousIndex)
                {
                    retained[index] = priorOwners[previousIndex];
                }
            }
        }

        private JsonElement? PrivateValue(
            string pointer,
            ScimPrivateFieldPath field,
            JsonObject? owner
        )
        {
            if (_pendingPrivateObjects is not null
                && _pendingPrivateObjects.TryGetValue(pointer, out var pending))
            {
                return pending.Value.ValueKind == JsonValueKind.Null
                    ? null
                    : pending.Value;
            }

            Stack<JsonElement>? appends = null;
            for (var index = _protected.Count - 1; index >= 0; index--)
            {
                var update = _protected[index];
                if (_owners is null
                    ? update.Path != pointer
                    : !ReferenceEquals(owner, _secretOwners[index])
                    || !update.Path.EndsWith("/" + ScimJsonPointer.Escape(field.Field.Name), StringComparison.Ordinal))
                {
                    continue;
                }

                if (!update.AppendsElements)
                {
                    return ApplyAppends(update.GetValue());
                }

                (appends ??= new Stack<JsonElement>()).Push(update.GetValue());
            }

            var initial = InitialPointer(owner, pointer);
            if (initial is null
                || _hasStoredWriteOnlyValue?.Invoke(initial) == false)
            {
                return ApplyAppends(default);
            }

            var value = _storedPrivateObject?.Invoke(initial);
            if (value is { } existing)
            {
                var valid = field.Field switch
                {
                    { MultiValued: true } => existing.ValueKind == JsonValueKind.Array,
                    { Type: ScimAttributeType.Complex } => existing.ValueKind == JsonValueKind.Object,
                    _ => ScimPrimitiveValue.IsValid(field.Field, existing),
                };

                if (valid)
                {
                    return ApplyAppends(existing);
                }
            }

            if (_storedPrivateObject is not null
                && value is null
                && _hasStoredWriteOnlyValue?.Invoke(initial) != true)
            {
                return ApplyAppends(default);
            }

            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The protected container state is unavailable.");

            JsonElement? ApplyAppends(
                JsonElement baseline
            )
            {
                if (appends is not null)
                {
                    foreach (var addition in appends)
                    {
                        baseline = AppendPrivateElements(field, baseline, addition, _evaluator) ?? baseline;
                    }
                }

                return baseline.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
                    ? null
                    : baseline;
            }
        }

        private HashSet<ScimAttributeDefinition>? PrivateSelectorFields(
            ScimPatchPath path,
            ScimAttributeDefinition list
        )
        {
            if (path.Selector is null || _enclosedPrivateObject)
            {
                return null;
            }

            HashSet<ScimAttributeDefinition>? fields = null;
            var prefix = (path.SelectsChildElements
                    ? path.Parent.Name + "." + list.Name
                    : list.Name)
                + ".";

            ScimPatchSelectorAuthorization.Validate(
                (schema, name) =>
                {
                    var protectedField = list.RequiresProtectedStorage || path.Parent.RequiresProtectedStorage;
                    if (name.StartsWith(prefix, StringComparison.Ordinal)
                        && list.TryGetSubAttribute(name[prefix.Length..], out var child))
                    {
                        protectedField |= child.RequiresProtectedStorage;
                        if (child.IsPrivateInput
                            || child.Returned == ScimReturned.Never)
                        {
                            (fields ??= []).Add(child);
                        }
                    }

                    return _canReadSelectorField?.Invoke(schema, name) ?? !protectedField;
                },
                path);

            return fields;
        }

        private JsonElement ComparisonElement(
            JsonNode? item,
            HashSet<ScimAttributeDefinition>? fields,
            string pointer
        )
        {
            if (fields is null
                || item is not JsonObject owner)
            {
                return JsonSerializer.SerializeToElement(item);
            }

            var comparison = owner
                .DeepClone()
                .AsObject();

            foreach (var field in fields)
            {
                var childPath = pointer + "/" + ScimJsonPointer.Escape(field.Name);
                var value = PrivateValue(childPath, ScimPrivateFieldPath.BindStored(_resource, childPath), owner);
                if (value is { } saved)
                {
                    comparison[field.Name] = JsonValue.Create(saved);
                }
            }

            return JsonSerializer.SerializeToElement(comparison);
        }
    }
}
