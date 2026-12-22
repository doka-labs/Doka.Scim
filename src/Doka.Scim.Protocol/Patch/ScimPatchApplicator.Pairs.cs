namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchApplicator
{
    internal sealed partial class Draft
    {
        // WHY: RFC 7644 section 3.5.2.3 replaces every record a value filter selects, and RFC 7643 section 2.4 asks
        // not to return one (type, value) pair twice. A replacement that makes records share a pair therefore keeps
        // one record: the first in list order, completed by the children of the others, with the replaced record's
        // children taking precedence, primary included.
        // https://www.rfc-editor.org/rfc/rfc7644#section-3.5.2.3
        // https://www.rfc-editor.org/rfc/rfc7643#section-2.4
        private void MergeReplacedPairs(
            string schemaId,
            ScimAttributeDefinition list,
            JsonArray array,
            List<int> positions,
            List<JsonObject> primaries
        )
        {
            if (!list.TryGetSubAttribute(ScimAttributeNames.Type, out var type)
                || !list.TryGetSubAttribute(ScimAttributeNames.Value, out var value)
                || list.SubAttributes.Any(IsSeparate)
                || ScimMultiValueIdentity.HasServerAssignedKey(schemaId, list)
                || (schemaId == ScimIdentitySchemas.Group.Id && list.Name == ScimAttributeNames.Members))
            {
                return;
            }

            var replaced = positions
                .Select(i => array[i])
                .OfType<JsonObject>()
                .ToHashSet(ReferenceEqualityComparer.Instance);

            Dictionary<(object?, object?), JsonObject> kept = [];
            List<int> merged = [];
            for (var i = 0; i < array.Count; i++)
            {
                if (array[i] is not JsonObject item)
                {
                    continue;
                }

                var pair = (PairKey(type, item), PairKey(value, item));
                if (pair is (null, null)
                    || kept.TryAdd(pair, item))
                {
                    continue;
                }

                var first = kept[pair];
                var itemReplaced = replaced.Contains(item);
                if (!itemReplaced
                    && !replaced.Contains(first))
                {
                    continue;
                }

                MergeRecord(first, item, itemReplaced);
                if (primaries.Remove(item)
                    && !primaries.Contains(first))
                {
                    primaries.Add(first);
                }

                merged.Add(i);
            }

            for (var n = merged.Count - 1; n >= 0; n--)
            {
                array.RemoveAt(merged[n]);
            }
        }

        private object? PairKey(
            ScimAttributeDefinition field,
            JsonObject item
        ) => item[field.Name] is { } node
            ? ScimMultiValueIdentity.ComponentKey(field, JsonSerializer.SerializeToElement(node), _evaluator)
            : null;

        private static void MergeRecord(
            JsonObject kept,
            JsonObject other,
            bool otherWins
        )
        {
            foreach (var (name, node) in other.ToList())
            {
                if (otherWins || !kept.ContainsKey(name))
                {
                    kept[name] = node?.DeepClone();
                }
            }
        }
    }
}
