namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimImportMap
{
    /// <summary>Reads every mapped field the record supplies and converts it to its SCIM value.</summary>
    /// <remarks>
    ///     A REST body is read like a merge patch, which refuses a value that replaces the part of a path a field lies
    ///     below; a file record skips such a field.
    /// </remarks>
    private IEnumerable<(Binding Binding, JsonElement Value)> Convert(
        JsonElement record,
        bool refuseUnheld
    )
    {
        foreach (var binding in _fields)
        {
            if (refuseUnheld
                ? ScimMergePatch.Read(record, binding.Field.SourcePath, out var input, true)
                == ScimMergePatch.Effect.Set
                : ScimImportPath.TryRead(record, binding.Field.SourcePath, out input))
            {
                yield return (binding, ConvertValue(binding, input));
            }
        }
    }

    private static JsonElement ConvertValue(
        Binding binding,
        JsonElement value
    )
    {
        if (binding.Field.Convert is { } convert)
        {
            try
            {
                value = ScimJsonInput
                    .ValidateImportValue(convert(value))
                    .Clone();
            }

            // WHY: Catch-all boundary around a host callback: any host failure becomes the documented SCIM error
            // without host detail, while cancellation and out-of-memory keep their identity.
            catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
            {
                throw Invalid();
            }
        }

        if (value.ValueKind == JsonValueKind.Undefined)
        {
            throw Invalid();
        }

        return value;
    }

    private static JsonObject Object(
        JsonObject parent,
        string name
    )
    {
        if (parent[name] is JsonObject existing)
        {
            return existing;
        }

        var result = new JsonObject();
        parent.Add(name, result);

        return result;
    }
}
