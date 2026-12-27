namespace Doka.Scim.Protocol.Resources;

/// <summary>
///     Decides whether two values of one attribute are the same value: a scalar by the characteristics of its
///     attribute, a complex value by its declared sub-attributes, and a list by its elements and how often each
///     occurs, whatever their order.
/// </summary>
/// <remarks>
///     WHY: The write grants and the ranks of the channels ask the same question, so one answer serves both. RFC 7643
///     section 2.4 gives the order of a multi-valued attribute no meaning. PATCH and the replacement keep the
///     positional comparison of <see cref="ScimReplacement" />, because they also decide which element is which.
/// </remarks>
internal static class ScimValueEquality
{
    internal static bool Equal(
        ScimAttributeDefinition field,
        JsonElement left,
        JsonElement right,
        ScimFilterEvaluator evaluator
    )
    {
        if (ScimScalarComparison.IsUnassigned(left)
            || ScimScalarComparison.IsUnassigned(right))
        {
            return ScimScalarComparison.IsUnassigned(left) && ScimScalarComparison.IsUnassigned(right);
        }

        if (left.ValueKind == JsonValueKind.Array
            || right.ValueKind == JsonValueKind.Array)
        {
            return left.ValueKind == right.ValueKind && SameElements(field, left, right, evaluator);
        }

        if (field.Type != ScimAttributeType.Complex)
        {
            // WHY: The same JSON value is equal under every characteristic, and most values of a write are unchanged.
            return JsonElement.DeepEquals(left, right) || evaluator.SameScalar(field, left, right);
        }

        return left.ValueKind == JsonValueKind.Object
            && right.ValueKind == JsonValueKind.Object
            && field.SubAttributes.All(child => Equal(
                child,
                left.MemberOrDefault(child.Name),
                right.MemberOrDefault(child.Name),
                evaluator));
    }

    /// <summary>Compares two lists as multisets without pairing every element with every other one.</summary>
    private static bool SameElements(
        ScimAttributeDefinition field,
        JsonElement left,
        JsonElement right,
        ScimFilterEvaluator evaluator
    )
    {
        if (left.GetArrayLength() != right.GetArrayLength())
        {
            return false;
        }

        // WHY: Equality is transitive, so elements that match at their own position can leave both lists. A list in
        // its stored order therefore needs no lookup.
        var moved = left
            .EnumerateArray()
            .Zip(right.EnumerateArray())
            .Where(pair => !Equal(field, pair.First, pair.Second, evaluator))
            .ToList();

        if (moved.Count < 2)
        {
            return moved.Count == 0;
        }

        // WHY: The key of an element reads each of its sub-attributes, so each lookup forms it only once.
        var remaining = new Dictionary<JsonElement, int>(moved.Count, new ElementComparer(field, evaluator));
        foreach (var (element, _) in moved)
        {
            CollectionsMarshal.GetValueRefOrAddDefault(remaining, element, out _)++;
        }

        foreach (var (_, element) in moved)
        {
            ref var count = ref CollectionsMarshal.GetValueRefOrNullRef(remaining, element);
            if (Unsafe.IsNullRef(ref count)
                || count == 0)
            {
                return false;
            }

            count--;
        }

        return true;
    }

    private static int Hash(
        ScimAttributeDefinition field,
        JsonElement value,
        ScimFilterEvaluator evaluator
    )
    {
        if (ScimScalarComparison.IsUnassigned(value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            var sum = 0;
            foreach (var element in value.EnumerateArray())
            {
                sum = unchecked(sum + Hash(field, element, evaluator));
            }

            return sum;
        }

        if (field.Type != ScimAttributeType.Complex)
        {
            return evaluator.ScalarHash(field, value);
        }

        var hash = new HashCode();
        foreach (var child in field.SubAttributes)
        {
            hash.Add(Hash(child, value.MemberOrDefault(child.Name), evaluator));
        }

        return hash.ToHashCode();
    }

    /// <summary>Finds candidates by hash and confirms each of them with the full comparison.</summary>
    private sealed class ElementComparer : IEqualityComparer<JsonElement>
    {
        private readonly ScimFilterEvaluator _evaluator;
        private readonly ScimAttributeDefinition _field;

        internal ElementComparer(
            ScimAttributeDefinition field,
            ScimFilterEvaluator evaluator
        )
        {
            _field = field;
            _evaluator = evaluator;
        }

        public bool Equals(
            JsonElement x,
            JsonElement y
        ) => Equal(_field, x, y, _evaluator);

        public int GetHashCode(
            JsonElement obj
        ) => Hash(_field, obj, _evaluator);
    }
}
