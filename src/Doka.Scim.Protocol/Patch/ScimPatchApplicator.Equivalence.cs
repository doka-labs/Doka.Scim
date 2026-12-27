namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        private bool RepeatsAssignedValue(
            string schemaId,
            ScimAttributeDefinition field,
            JsonNode existing,
            ScimPatchAction action,
            JsonElement value,
            string location
        )
        {
            if (field is { MultiValued: false, Type: ScimAttributeType.Complex })
            {
                return EquivalentElement(field, existing, value, partialObject: true);
            }

            if (existing is not JsonArray entries
                || value.ValueKind != JsonValueKind.Array)
            {
                return Equivalent(field, existing, value);
            }

            if (action != ScimPatchAction.Add
                && entries.Count != value.GetArrayLength())
            {
                return false;
            }

            var known = action == ScimPatchAction.Add
                ? new ScimPatchEntryIndex(field, _evaluator, entries)
                : null;

            var position = 0;
            foreach (var item in value.EnumerateArray())
            {
                var index = position++;
                if (known is not null)
                {
                    index = -1;
                    var suppliesPrivateChild = item.ValueKind == JsonValueKind.Object
                        && item
                            .EnumerateObject()
                            .Any(member => field.TryGetSubAttribute(member.Name, out var child) && IsSeparate(child));

                    foreach (var candidate in known.Candidates(item))
                    {
                        if (entries[candidate] is not { } entry
                            || !EquivalentElement(field, entry, item, immutableElement: true))
                        {
                            continue;
                        }

                        if (index >= 0)
                        {
                            return false;
                        }

                        index = candidate;
                        if (!suppliesPrivateChild)
                        {
                            break;
                        }
                    }

                    if (index < 0)
                    {
                        return false;
                    }
                }
                else if (entries[index] is not { } entry
                    || !EquivalentElement(field, entry, item, immutableElement: true))
                {
                    return false;
                }

                if (entries[index] is JsonObject owner)
                {
                    ApplyPrivateChildren(
                        schemaId,
                        owner,
                        field,
                        action,
                        item,
                        location + "/" + index.ToString(CultureInfo.InvariantCulture));
                }
            }

            return true;
        }

        private bool Equivalent(
            ScimAttributeDefinition field,
            JsonNode node,
            JsonElement value
        )
        {
            if (!field.MultiValued)
            {
                return EquivalentElement(field, node, value);
            }

            if (node is not JsonArray array
                || value.ValueKind != JsonValueKind.Array
                || array.Count != value.GetArrayLength())
            {
                return false;
            }

            var index = 0;
            foreach (var element in value.EnumerateArray())
            {
                if (array[index++] is not { } entry
                    || !EquivalentElement(field, entry, element))
                {
                    return false;
                }
            }

            return true;
        }

        private bool EquivalentElement(
            ScimAttributeDefinition field,
            JsonNode node,
            JsonElement value,
            bool partialObject = false,
            bool immutableElement = false
        )
        {
            if (field.Type != ScimAttributeType.Complex)
            {
                if (!ScimPrimitiveValue.IsValid(field, value))
                {
                    throw InvalidValue();
                }

                return _evaluator.AreEqual(
                    field,
                    JsonSerializer.SerializeToElement(node),
                    value,
                    standardUserName: false);
            }

            if (node is not JsonObject obj
                || value.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var count = 0;
            foreach (var member in value.EnumerateObject())
            {
                if (!field.TryGetSubAttribute(member.Name, out var child))
                {
                    return false;
                }

                AssertWritable(child);
                if ((partialObject || immutableElement)
                    && IsSeparate(child))
                {
                    continue;
                }

                if (obj[child.Name] is not { } other
                    || !Equivalent(child, other, member.Value))
                {
                    return false;
                }

                count++;
            }

            if (partialObject || count == obj.Count)
            {
                return true;
            }

            return count
                == obj.Count(entry
                    => !field.TryGetSubAttribute(entry.Key, out var child)
                    || child.Mutability != ScimMutability.ReadOnly);
        }
    }
}
