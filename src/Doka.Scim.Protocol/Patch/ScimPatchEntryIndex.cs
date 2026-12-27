namespace Doka.Scim.Protocol.Patch;

/// <summary>
///     Narrows the entries of one list to those that can equal a value of a PATCH operation. The caller confirms
///     each candidate with the full comparison.
/// </summary>
/// <remarks>
///     WHY: An entry and an input that the full comparison accepts always share a key, so no equal entry is missed.
///     Unlike entries can share a key as well. The key is the sum over the assigned sub-attributes a client writes
///     in public form: a read-only one never takes part in the comparison, and a protected one never enters a key.
///     The values of a multi-valued sub-attribute count in their order, because the comparison reads them so.
/// </remarks>
internal sealed class ScimPatchEntryIndex
{
    private readonly ScimFilterEvaluator _evaluator;
    private readonly ScimAttributeDefinition _field;
    private readonly Dictionary<int, List<int>> _positions = [];
    private int _count;

    internal ScimPatchEntryIndex(
        ScimAttributeDefinition field,
        ScimFilterEvaluator evaluator,
        JsonArray entries
    )
    {
        _field = field;
        _evaluator = evaluator;
        foreach (var entry in entries)
        {
            Add(entry);
        }
    }

    /// <summary>Adds the entry that follows the last one at the end of the list.</summary>
    internal void Add(
        JsonNode? entry
    )
    {
        var key = Key(JsonSerializer.SerializeToElement(entry), out _);
        if (!_positions.TryGetValue(key, out var positions))
        {
            _positions.Add(key, positions = []);
        }

        positions.Add(_count++);
    }

    /// <summary>Lists the positions of the possible matches in the order of the list.</summary>
    internal IEnumerable<int> Candidates(
        JsonElement input
    )
    {
        var key = Key(input, out var valid);

        // WHY: The full comparison names the error of a value the client may not send, so such a value meets every
        // entry. It ends the request, so this happens once.
        if (!valid)
        {
            return Enumerable.Range(0, _count);
        }

        return _positions.TryGetValue(key, out var positions)
            ? positions
            : [];
    }

    private int Key(
        JsonElement value,
        out bool valid
    )
    {
        valid = true;
        if (_field.Type != ScimAttributeType.Complex)
        {
            return Key(_field, value, ref valid);
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            return 0;
        }

        var key = 0;
        foreach (var member in value.EnumerateObject())
        {
            if (!_field.TryGetSubAttribute(member.Name, out var child)
                || child.IsPrivateInput
                || child.RequiresProtectedStorage)
            {
                continue;
            }

            if (child.Mutability == ScimMutability.ReadOnly)
            {
                valid = false;
                continue;
            }

            if (ScimScalarComparison.IsUnassigned(member.Value))
            {
                continue;
            }

            var part = new HashCode();
            part.Add(child.Name);
            if (member.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in member.Value.EnumerateArray())
                {
                    part.Add(Key(child, item, ref valid));
                }
            }
            else
            {
                part.Add(Key(child, member.Value, ref valid));
            }

            key = unchecked(key + part.ToHashCode());
        }

        return key;
    }

    private int Key(
        ScimAttributeDefinition field,
        JsonElement value,
        ref bool valid
    )
    {
        if (field.Type == ScimAttributeType.Complex)
        {
            return 0;
        }

        if (ScimPrimitiveValue.IsValid(field, value))
        {
            return _evaluator.ScalarHash(field, value);
        }

        valid = false;

        return 0;
    }
}
