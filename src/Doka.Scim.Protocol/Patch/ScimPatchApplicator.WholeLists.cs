namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        private void ApplyWholeList(
            string schemaId,
            JsonObject container,
            ScimAttributeDefinition field,
            ScimPatchAction action,
            JsonElement value,
            string location
        )
        {
            if (value.ValueKind != JsonValueKind.Array)
            {
                throw InvalidValue();
            }

            var old = container[field.Name] as JsonArray;
            var entries = action == ScimPatchAction.Add && old is not null
                ? old
                : [];

            List<JsonObject> primaries = [];
            if (!ScimMultiValueIdentity.HasServerAssignedKey(schemaId, field))
            {
                ScimMultiValueIdentity.Validate(schemaId, field, value, _evaluator);
            }

            var members = GroupMemberIndex(schemaId, field, old);
            var known = action == ScimPatchAction.Add && members is null
                ? new ScimPatchEntryIndex(field, _evaluator, entries)
                : null;

            var incomingMemberIds = new HashSet<string>(StringComparer.Ordinal);
            var primaryCount = 0;
            foreach (var input in value.EnumerateArray())
            {
                var continuing = ContinuingMember(field, input, members, incomingMemberIds, ref primaryCount);
                if (action == ScimPatchAction.Add
                    && continuing is not null)
                {
                    Merge(
                        schemaId,
                        continuing.Value.Object,
                        field,
                        action,
                        input,
                        location + "/" + continuing.Value.Position.ToString(CultureInfo.InvariantCulture));

                    continue;
                }

                if (known is not null
                    && known
                        .Candidates(input)
                        .Any(position
                            => entries[position] is { } existing && EquivalentElement(field, existing, input)))
                {
                    continue;
                }

                AppendWholeListEntry(
                    schemaId,
                    entries,
                    primaries,
                    field,
                    action,
                    input,
                    continuing,
                    location);

                known?.Add(entries[^1]);
            }

            if (action == ScimPatchAction.Replace
                && members is null
                && old is { Count: > 0 }
                && entries.Count > 0
                && field.SubAttributes.Any(child
                    => child.Mutability is ScimMutability.Immutable or ScimMutability.ReadOnly))
            {
                RetainMatchedEntries(schemaId, field, old, entries);
            }

            PromotePrimary(schemaId, field, entries, primaries, location);
            if (!ReferenceEquals(entries, old)
                && entries.Count > 0)
            {
                container[field.Name] = entries;
            }

            NormalizeEmpty(container, field, entries);
        }

        private (JsonObject Object, int Position)? ContinuingMember(
            ScimAttributeDefinition field,
            JsonElement input,
            Dictionary<string, (JsonObject Object, int Position)>? members,
            HashSet<string> incomingMemberIds,
            ref int primaryCount
        )
        {
            if (field.Type != ScimAttributeType.Complex
                || input.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (field.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary)
                && primary.Type == ScimAttributeType.Boolean
                && input
                    .EnumerateObject()
                    .Any(p => p.Name.Equals(ScimAttributeNames.Primary, StringComparison.OrdinalIgnoreCase)
                        && p.Value.ValueKind == JsonValueKind.True)
                && ++primaryCount > 1)
            {
                throw InvalidValue();
            }

            if (members is null
                || MemberId(input) is not { } id)
            {
                return null;
            }

            if (!incomingMemberIds.Add(id))
            {
                throw InvalidValue();
            }

            return members.TryGetValue(id, out var existing)
                ? existing
                : null;
        }

        private void AppendWholeListEntry(
            string schemaId,
            JsonArray entries,
            List<JsonObject> primaries,
            ScimAttributeDefinition field,
            ScimPatchAction action,
            JsonElement input,
            (JsonObject Object, int Position)? continuing,
            string location
        )
        {
            if (field.Type != ScimAttributeType.Complex)
            {
                if (!ScimPrimitiveValue.IsValid(field, input))
                {
                    throw InvalidValue();
                }

                entries.Add(JsonValue.Create(input.Clone()));

                return;
            }

            var item = continuing
                    ?.Object
                    .DeepClone()
                    .AsObject()
                ?? new JsonObject();

            var selected = Merge(
                schemaId,
                item,
                field,
                action,
                input,
                location + "/" + entries.Count.ToString(CultureInfo.InvariantCulture));

            entries.Add(item);
            if (selected)
            {
                primaries.Add(item);
            }
        }

        private void RetainMatchedEntries(
            string schemaId,
            ScimAttributeDefinition field,
            JsonArray old,
            JsonArray entries
        )
        {
            var matches = ScimReplacement.MergeMatchedEntries(
                schemaId,
                field,
                JsonSerializer.SerializeToElement(old),
                entries,
                _evaluator,
                _resolveGroupMemberId);

            if (_owners is null
                || ScimStandardSchemas.Registry.TryResolveSchemaPrefix(schemaId, out _))
            {
                return;
            }

            var secretOwners = _secretOwners.Count == 0
                ? null
                : new Dictionary<JsonObject, JsonObject>(ReferenceEqualityComparer.Instance);

            for (var index = 0; index < matches.Length; index++)
            {
                if (matches[index] is not { } prior
                    || old[prior] is not JsonObject previous
                    || entries[index] is not JsonObject next)
                {
                    continue;
                }

                _owners.Transfer(previous, next);
                secretOwners?.Add(previous, next);
            }

            if (secretOwners is null)
            {
                return;
            }

            for (var index = 0; index < _secretOwners.Count; index++)
            {
                if (secretOwners.TryGetValue(_secretOwners[index], out var next))
                {
                    _secretOwners[index] = next;
                }
            }
        }

        private Dictionary<string, (JsonObject Object, int Position)>? GroupMemberIndex(
            string schemaId,
            ScimAttributeDefinition field,
            JsonArray? old
        )
        {
            if (schemaId != ScimIdentitySchemas.Group.Id
                || !_resource.BaseSchema.TryGetAttribute(ScimAttributeNames.Members, out var members)
                || !ReferenceEquals(members, field))
            {
                return null;
            }

            var index = new Dictionary<string, (JsonObject Object, int Position)>(StringComparer.Ordinal);
            if (old is not null)
            {
                for (var i = 0; i < old.Count; i++)
                {
                    if (old[i] is JsonObject item
                        && MemberId(JsonSerializer.SerializeToElement(item)) is { } id)
                    {
                        if (!index.TryAdd(id, (item, i)))
                        {
                            throw InvalidValue();
                        }
                    }
                }
            }

            return index;
        }

        private string? MemberId(
            JsonElement member
        )
        {
            if (_resolveGroupMemberId is not null)
            {
                return _resolveGroupMemberId(member);
            }

            foreach (var property in member.EnumerateObject())
            {
                if (property.Name.Equals(ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String)
                {
                    return property.Value.GetString();
                }
            }

            return null;
        }
    }
}
