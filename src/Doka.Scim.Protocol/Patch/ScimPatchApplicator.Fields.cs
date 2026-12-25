namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        private void ApplyField(
            string schemaId,
            JsonObject container,
            ScimAttributeDefinition field,
            ScimPatchAction action,
            JsonElement value,
            string pointer,
            bool immutableOwner = false
        )
        {
            AssertWritable(field);
            var location = pointer + "/" + ScimJsonPointer.Escape(field.Name);
            if (!field.MultiValued
                && value.ValueKind == JsonValueKind.Array)
            {
                throw InvalidValue();
            }

            if (action == ScimPatchAction.Add
                && field.MultiValued
                && (value.ValueKind == JsonValueKind.Null
                    || (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0)))
            {
                AcceptEmptyAddition(container, field, value, location);
                return;
            }

            var clear = action == ScimPatchAction.Remove
                || value.ValueKind == JsonValueKind.Null
                || (field.MultiValued
                    && value.ValueKind == JsonValueKind.Array
                    && value.GetArrayLength() == 0
                    && action == ScimPatchAction.Replace);

            if (field.Required && clear)
            {
                throw Mutability();
            }

            if (IsSeparate(field))
            {
                AssignSeparate(
                    container,
                    field,
                    action,
                    value,
                    location,
                    clear,
                    immutableOwner);

                return;
            }

            var existing = container[field.Name];
            if ((immutableOwner || field.Mutability == ScimMutability.Immutable)
                && KeepsImmutableValue(
                    schemaId,
                    field,
                    existing,
                    action,
                    value,
                    location,
                    clear,
                    immutableOwner))
            {
                return;
            }

            if (clear)
            {
                container.Remove(field.Name);
                return;
            }

            AssignValue(
                schemaId,
                container,
                field,
                existing,
                action,
                value,
                location);
        }

        private void AcceptEmptyAddition(
            JsonObject container,
            ScimAttributeDefinition field,
            JsonElement value,
            string location
        )
        {
            if (IsSeparate(field)
                && _canWritePrivateField is not null)
            {
                ScimPrivateFieldPath
                    .Bind(_resource, location)
                    .Authorize(_canWritePrivateField, value);
            }

            if (field.Required
                && !(IsSeparate(field)
                    ? HasProtectedValue(location)
                    : container[field.Name] is JsonArray { Count: > 0 }))
            {
                throw Mutability();
            }
        }

        private void AssignSeparate(
            JsonObject container,
            ScimAttributeDefinition field,
            ScimPatchAction action,
            JsonElement value,
            string location,
            bool clear,
            bool immutableOwner
        )
        {
            var descriptor = ScimPrivateFieldPath.Bind(_resource, location);
            var submitted = clear
                ? JsonSerializer.SerializeToElement<object?>(null)
                : value;

            if (_canWritePrivateField is not null)
            {
                descriptor.Authorize(_canWritePrivateField, submitted);
            }

            var validated = ScimResourceInputValidator.BindPrivateValue(_resource, descriptor, submitted, _evaluator);

            var assignsValue = !clear;
            if (immutableOwner && HasProtectedValue(location) != assignsValue)
            {
                throw Mutability();
            }

            if (_owners is not null)
            {
                _secretOwners.Add(container);
            }

            _protected.Add(new ScimWriteOnlyInput(location, validated, action == ScimPatchAction.Add));
            if (IsPrimary(field))
            {
                (_primaryOverrides ??= new Dictionary<JsonObject, bool>(ReferenceEqualityComparer.Instance))
                    [container] = validated.ValueKind == JsonValueKind.True;
            }

            container.Remove(field.Name);
        }

        /// <summary>Returns whether an immutable field or owner settles the assignment without a write.</summary>
        private bool KeepsImmutableValue(
            string schemaId,
            ScimAttributeDefinition field,
            JsonNode? existing,
            ScimPatchAction action,
            JsonElement value,
            string location,
            bool clear,
            bool immutableOwner
        )
        {
            if (existing is not null and not JsonArray { Count: 0 })
            {
                if (clear || !RepeatsAssignedValue(schemaId, field, existing, action, value, location))
                {
                    throw Mutability();
                }

                if (existing is JsonObject immutableObject)
                {
                    ApplyPrivateChildren(schemaId, immutableObject, field, action, value, location);
                }

                return true;
            }

            if (clear || (field.MultiValued && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0))
            {
                return true;
            }

            if (immutableOwner)
            {
                throw Mutability();
            }

            return false;
        }

        private void AssignValue(
            string schemaId,
            JsonObject container,
            ScimAttributeDefinition field,
            JsonNode? existing,
            ScimPatchAction action,
            JsonElement value,
            string location
        )
        {
            if (field.MultiValued)
            {
                ApplyWholeList(schemaId, container, field, action, value, location);
            }
            else if (field.Type == ScimAttributeType.Complex)
            {
                var obj = existing as JsonObject ?? new JsonObject();
                Merge(schemaId, obj, field, action, value, location);
                if (existing is null)
                {
                    container[field.Name] = obj;
                }
            }
            else
            {
                if (!ScimPrimitiveValue.IsValid(field, value))
                {
                    throw InvalidValue();
                }

                if (existing is null
                    || action != ScimPatchAction.Add
                    || !_evaluator.AreEqual(
                        field,
                        JsonSerializer.SerializeToElement(existing),
                        value,
                        standardUserName: schemaId == ScimIdentitySchemas.User.Id && location == "/userName"))
                {
                    container[field.Name] = JsonValue.Create(value.Clone());
                }
            }
        }

        private bool Merge(
            string schemaId,
            JsonObject item,
            ScimAttributeDefinition parent,
            ScimPatchAction action,
            JsonElement value,
            string location
        )
        {
            if (value.ValueKind != JsonValueKind.Object)
            {
                throw InvalidValue();
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var primary = false;
            foreach (var property in value.EnumerateObject())
            {
                if (!parent.TryGetSubAttribute(property.Name, out var member))
                {
                    continue;
                }

                if (!seen.Add(member.Name))
                {
                    throw ScimJsonInput.Duplicate();
                }

                ApplyField(schemaId, item, member, action, property.Value, location);
                primary |= IsPrimary(member)
                    && property.Value.ValueKind == JsonValueKind.True
                    && (IsSeparate(member) || IsTrue(item[member.Name]));
            }

            return primary;
        }

        private void ApplyPrivateChildren(
            string schemaId,
            JsonObject owner,
            ScimAttributeDefinition field,
            ScimPatchAction action,
            JsonElement value,
            string location
        )
        {
            foreach (var member in value.EnumerateObject())
            {
                if (field.TryGetSubAttribute(member.Name, out var child)
                    && IsSeparate(child))
                {
                    ApplyField(
                        schemaId,
                        owner,
                        child,
                        action,
                        member.Value,
                        location,
                        immutableOwner: true);
                }
            }
        }
    }
}
