namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        private void ApplyList(
            JsonObject container,
            ScimAttributeDefinition list,
            ScimAttributeDefinition? field,
            ScimPatchPath path,
            ScimPatchAction action,
            JsonElement value,
            string pointer,
            bool immutableOwner = false,
            bool agreedElement = false
        )
        {
            var array = container[list.Name] as JsonArray;
            var predicate = path.Selector is null
                ? null
                : _evaluator.BindSelector(path.Selector, list, path.SchemaId);

            var positions = SelectedPositions(array, list, path, predicate, pointer);
            if (array is null
                || positions.Count == 0)
            {
                ApplyWithoutMatch(
                    container,
                    list,
                    field,
                    path,
                    action,
                    value,
                    pointer,
                    predicate is not null,
                    agreedElement);

                return;
            }

            var clear = action == ScimPatchAction.Remove || value.ValueKind == JsonValueKind.Null;

            // WHY: An operation without a selector addresses the whole list already, and a list below a
            // single-valued parent is one field.
            var addressed = predicate is null || path.SelectsChildElements
                ? []
                : positions
                    .Select(position => array[position])
                    .ToList();

            foreach (var element in addressed)
            {
                AddressElement(path.SchemaId, list, element, clear);
            }

            if (field is null && clear)
            {
                RemoveElements(container, list, array, positions, immutableOwner);
                return;
            }

            var omitted = OmittedChildren(list, field, action, value, predicate is not null);
            List<JsonObject> primaries = [];
            for (var n = positions.Count - 1; n >= 0; n--)
            {
                var i = positions[n];
                var itemPointer = pointer + "/" + list.Name + "/" + i.ToString(CultureInfo.InvariantCulture);
                if (field is not null)
                {
                    var item = array[i] as JsonObject ?? throw InvalidValue();
                    if (ApplySelectedField(
                        path.SchemaId,
                        item,
                        list,
                        field,
                        action,
                        value,
                        itemPointer,
                        clear))
                    {
                        primaries.Add(item);
                    }
                }
                else if (list.Type == ScimAttributeType.Complex)
                {
                    var item = array[i] as JsonObject ?? throw InvalidValue();
                    var immutableRecord = immutableOwner || list.Mutability == ScimMutability.Immutable;
                    if (ReplaceSelectedRecord(
                        path.SchemaId,
                        item,
                        list,
                        action,
                        value,
                        itemPointer,
                        omitted,
                        immutableRecord))
                    {
                        primaries.Add(item);
                    }
                }
                else
                {
                    ReplaceSelectedValue(array, i, list, value, immutableOwner);
                }
            }

            // WHY: The operation can move an element to another type value, and then it wrote both groups.
            foreach (var element in addressed)
            {
                AddressElement(path.SchemaId, list, element, clear);
            }

            if (field is null
                && action == ScimPatchAction.Replace
                && predicate is not null
                && list.Type == ScimAttributeType.Complex)
            {
                MergeReplacedPairs(path.SchemaId, list, array, positions, primaries);
            }

            PromotePrimary(path.SchemaId, list, array, primaries, pointer + "/" + ScimJsonPointer.Escape(list.Name));
            NormalizeEmpty(container, list, array);
            if (agreedElement
                && clear
                && field is not null
                && path.AgreedSeed() is { } seed)
            {
                // WHY: An agreed element whose mapped member is gone keeps only the values that identify it; such
                // an element carries nothing of its own, so it goes with the member.
                RemoveElements(
                    container,
                    list,
                    array,
                    positions
                        .Where(i => array[i] is JsonObject item && item.All(member => seed.ContainsKey(member.Key)))

                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToList(),
                    immutableOwner);
            }
        }

        private List<int> SelectedPositions(
            JsonArray? array,
            ScimAttributeDefinition list,
            ScimPatchPath path,
            Func<JsonElement, bool>? predicate,
            string pointer
        )
        {
            var fields = PrivateSelectorFields(path, list);
            List<int> positions = [];
            if (array is null)
            {
                return positions;
            }

            for (var i = 0; i < array.Count; i++)
            {
                if (predicate is null
                    || predicate(
                        ComparisonElement(
                            array[i],
                            fields,
                            fields is null
                                ? string.Empty
                                : pointer
                                + "/"
                                + ScimJsonPointer.Escape(list.Name)
                                + "/"
                                + i.ToString(CultureInfo.InvariantCulture))))
                {
                    positions.Add(i);
                }
            }

            return positions;
        }

        private void ApplyWithoutMatch(
            JsonObject container,
            ScimAttributeDefinition list,
            ScimAttributeDefinition? field,
            ScimPatchPath path,
            ScimPatchAction action,
            JsonElement value,
            string pointer,
            bool selected,
            bool agreedElement
        )
        {
            if (action == ScimPatchAction.Remove)
            {
                return;
            }

            if (selected
                && agreedElement
                && field is not null
                && path.AgreedSeed() is { } seed)
            {
                AddAgreedElement(
                    container,
                    list,
                    field,
                    path,
                    action,
                    value,
                    pointer,
                    seed);

                return;
            }

            if (selected || field is null)
            {
                throw NoTarget();
            }

            if (value.ValueKind == JsonValueKind.Null
                || (field.MultiValued && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0))
            {
                return;
            }

            var first = new JsonObject();
            container[list.Name] = new JsonArray(first);
            ApplyField(
                path.SchemaId,
                first,
                field,
                action,
                value,
                pointer + "/" + ScimJsonPointer.Escape(list.Name) + "/0");
        }

        private void AddAgreedElement(
            JsonObject container,
            ScimAttributeDefinition list,
            ScimAttributeDefinition field,
            ScimPatchPath path,
            ScimPatchAction action,
            JsonElement value,
            string pointer,
            JsonObject seed
        )
        {
            if (container[list.Name] is not JsonArray array)
            {
                array = [];
                container[list.Name] = array;
            }

            array.Add(seed);
            ApplyField(
                path.SchemaId,
                seed,
                field,
                action,
                value,
                pointer
                + "/"
                + ScimJsonPointer.Escape(list.Name)
                + "/"
                + (array.Count - 1).ToString(CultureInfo.InvariantCulture));

            AddressElement(path.SchemaId, list, seed, false);
        }

        private static ScimAttributeDefinition[] OmittedChildren(
            ScimAttributeDefinition list,
            ScimAttributeDefinition? field,
            ScimPatchAction action,
            JsonElement value,
            bool selected
        )
        {
            if (action != ScimPatchAction.Replace
                || !selected
                || field is not null
                || list.Type != ScimAttributeType.Complex)
            {
                return [];
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                throw InvalidValue();
            }

            var supplied = value
                .EnumerateObject()
                .Select(property => property.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            return list
                .SubAttributes
                .Where(child => child.Mutability is not (ScimMutability.Immutable or ScimMutability.ReadOnly)
                    && !supplied.Contains(child.Name))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        private bool ApplySelectedField(
            string schemaId,
            JsonObject item,
            ScimAttributeDefinition list,
            ScimAttributeDefinition field,
            ScimPatchAction action,
            JsonElement value,
            string itemPointer,
            bool clear
        )
        {
            ApplyField(
                schemaId,
                item,
                field,
                action,
                value,
                itemPointer,
                list.Mutability == ScimMutability.Immutable);

            return IsPrimary(field)
                && !clear
                && (IsSeparate(field)
                    ? value.ValueKind == JsonValueKind.True
                    : IsTrue(item[field.Name]));
        }

        private bool ReplaceSelectedRecord(
            string schemaId,
            JsonObject item,
            ScimAttributeDefinition list,
            ScimPatchAction action,
            JsonElement value,
            string itemPointer,
            ScimAttributeDefinition[] omitted,
            bool immutableRecord
        )
        {
            foreach (var child in omitted)
            {
                if (!IsAssignedChild(item, child, itemPointer))
                {
                    continue;
                }

                if (immutableRecord)
                {
                    throw Mutability();
                }

                ApplyField(schemaId, item, child, ScimPatchAction.Remove, default, itemPointer);
            }

            if (!immutableRecord)
            {
                return Merge(schemaId, item, list, action, value, itemPointer);
            }

            if (!EquivalentElement(list, item, value, partialObject: true))
            {
                throw Mutability();
            }

            ApplyPrivateChildren(schemaId, item, list, action, value, itemPointer);

            return false;
        }

        private bool IsAssignedChild(
            JsonObject item,
            ScimAttributeDefinition child,
            string itemPointer
        )
        {
            if (!IsSeparate(child))
            {
                return item[child.Name] is not null and not JsonArray { Count: 0 };
            }

            var location = itemPointer + "/" + ScimJsonPointer.Escape(child.Name);
            if (_hasStoredWriteOnlyValue is null
                && _storedPrivateObject is not null)
            {
                return PrivateValue(location, ScimPrivateFieldPath.Bind(_resource, location), item) is { } stored
                    && !ScimScalarComparison.IsUnassigned(stored);
            }

            return HasProtectedValue(location);
        }

        private void ReplaceSelectedValue(
            JsonArray array,
            int index,
            ScimAttributeDefinition list,
            JsonElement value,
            bool immutableOwner
        )
        {
            if (!ScimPrimitiveValue.IsValid(list, value))
            {
                throw InvalidValue();
            }

            if (_evaluator.AreEqual(
                list,
                JsonSerializer.SerializeToElement(array[index]),
                value,
                standardUserName: false))
            {
                return;
            }

            if (immutableOwner || list.Mutability == ScimMutability.Immutable)
            {
                throw Mutability();
            }

            array[index] = JsonValue.Create(value.Clone());
        }

        private static void RemoveElements(
            JsonObject container,
            ScimAttributeDefinition field,
            JsonArray entries,
            List<int> positions,
            bool immutableOwner = false
        )
        {
            if (positions.Count == 0)
            {
                return;
            }

            if (immutableOwner || field.Mutability == ScimMutability.Immutable)
            {
                throw Mutability();
            }

            if (positions.Count == 1)
            {
                entries.RemoveAt(positions[0]);
            }
            else if (positions.Count == entries.Count)
            {
                entries.Clear();
            }
            else
            {
                // WHY: Both selectors collect positions in ascending order. Detach each survivor before moving it.
                var write = positions[0];
                var nextRemoval = 1;
                for (var read = write + 1; read < entries.Count; read++)
                {
                    if (nextRemoval < positions.Count
                        && read == positions[nextRemoval])
                    {
                        nextRemoval++;
                        continue;
                    }

                    var survivor = entries[read];
                    entries[read] = null;
                    entries[write++] = survivor;
                }

                while (entries.Count > write)
                {
                    entries.RemoveAt(entries.Count - 1);
                }
            }

            NormalizeEmpty(container, field, entries);
        }

        private static void NormalizeEmpty(
            JsonObject container,
            ScimAttributeDefinition field,
            JsonArray entries
        )
        {
            if (entries.Count > 0)
            {
                return;
            }

            if (field.Required)
            {
                throw Mutability();
            }

            container.Remove(field.Name);
        }
    }
}
