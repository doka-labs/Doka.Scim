namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimImportMap
{
    /// <summary>
    ///     Lists the given fields that a mapped attribute covers and a complete record lacks, leaves null or leaves
    ///     empty: per type value of a list and per part of a complex value.
    /// </summary>
    /// <param name="record">The customer record.</param>
    /// <param name="own">The fields the channel wrote on the resource of the record.</param>
    /// <returns>The fields to clear; a field outside the map stays, because the record cannot name it.</returns>
    /// <exception cref="ScimProtocolException">A value of the record failed its conversion.</exception>
    internal IReadOnlyList<ScimChannelField> Omitted(
        JsonElement record,
        ImmutableArray<ScimChannelField> own
    )
    {
        List<ScimChannelField> omitted = [];
        foreach (var binding in _fields)
        {
            var fields = own
                .Where(field => Covers(binding, field))
                .ToList();

            if (fields.Count == 0)
            {
                continue;
            }

            var value = ScimMergePatch.Read(record, binding.Field.SourcePath, out var input, false)
                == ScimMergePatch.Effect.Set
                    ? ConvertValue(binding, input)
                    : default;

            omitted.AddRange(fields.Where(field => !Supplies(binding, value, field)));
        }

        return omitted;
    }

    private static bool Covers(
        Binding binding,
        ScimChannelField field
    )
    {
        if (binding.Schema.Id != field.SchemaId)
        {
            return false;
        }

        var path = ScimChannelElements.AttributePath(field.Path);

        return binding.Parent == binding.Target
            ? path == binding.Parent.Name || path.StartsWith(binding.Parent.Name + ".", StringComparison.Ordinal)
            : path == binding.Parent.Name + "." + binding.Target.Name;
    }

    /// <summary>Gets whether the value of a mapped attribute assigns the field.</summary>
    private static bool Supplies(
        Binding binding,
        JsonElement value,
        ScimChannelField field
    ) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => false,
        JsonValueKind.Array when value.GetArrayLength() == 0 => false,
        JsonValueKind.Array when ScimChannelElements.IsTyped(binding.Target) => value
            .EnumerateArray()
            .Any(element => ScimChannelElements.FieldPath(
                    binding.Target,
                    ScimChannelElements.Key(binding.Target, TypeValue(element)))
                == field.Path),
        JsonValueKind.Object when binding.Target is { Type: ScimAttributeType.Complex, MultiValued: false } => value
            .EnumerateObject()
            .Any(member => member.Value.ValueKind != JsonValueKind.Null
                && field.Path.Equals(binding.Target.Name + "." + member.Name, StringComparison.OrdinalIgnoreCase)),
        _ => true,
    };

    private static string? TypeValue(
        JsonElement element
    )
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var type = element
            .EnumerateObject()
            .FirstOrDefault(member => member.Name.Equals(ScimAttributeNames.Type, StringComparison.OrdinalIgnoreCase))
            .Value;

        return type.ValueKind == JsonValueKind.String
            ? type.GetString()
            : null;
    }
}
