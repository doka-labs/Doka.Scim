namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimImportMap
{
    /// <summary>
    ///     Writes every mapped field the customer record can show from the SCIM resource into the record: a field
    ///     without a conversion takes the SCIM value, and a field with a conversion takes the value of its read-back
    ///     conversion. A field with a conversion but without a read-back conversion is left out.
    /// </summary>
    internal void Render(
        JsonObject resource,
        JsonObject record
    )
    {
        foreach (var binding in _fields.Where(binding => binding.Field.Convert is null
            || binding.Field.ConvertBack is not null))
        {
            var container = binding.Schema == Type.BaseSchema
                ? resource
                : resource.MemberIgnoringCase(binding.Schema.Id) as JsonObject;

            var value = container.MemberIgnoringCase(binding.Parent.Name);
            if (binding.Parent != binding.Target)
            {
                value = (value as JsonObject).MemberIgnoringCase(binding.Target.Name);
            }

            if (value is null)
            {
                continue;
            }

            var shown = binding.Field.ConvertBack is { } convertBack
                ? ConvertBack(convertBack, value)
                : value.DeepClone();

            if (shown is not null)
            {
                Place(record, binding.Field.SourcePath, shown);
            }
        }
    }

    /// <summary>Finds the mapped field whose customer path, joined by dots, is the given name.</summary>
    internal Binding? FindField(
        string name
    ) => _fields.FirstOrDefault(binding => string.Equals(
        string.Join('.', binding.Field.SourcePath),
        name,
        StringComparison.Ordinal));

    /// <summary>Gets whether the channel may read the SCIM attribute the field maps to.</summary>
    internal static bool CanRead(
        Binding binding,
        Func<string, string, bool> canReadField
    ) => Visible(binding, canReadField);

    /// <summary>Gets the SCIM attribute path of the field, qualified by its schema when that is an extension.</summary>
    internal string FilterPath(
        Binding binding
    ) => PatchPath(binding);

    /// <summary>
    ///     Converts the text of a customer value into the SCIM literal an equality filter compares the field with.
    /// </summary>
    /// <remarks>
    ///     A field without a conversion holds the SCIM value, so the text of a Boolean or a number is taken as that
    ///     literal; any other text is a string, which the SCIM filter refuses for an attribute of another type. A
    ///     converted field receives the text as a JSON string.
    /// </remarks>
    internal static string FilterLiteral(
        Binding binding,
        string text
    )
    {
        using var input = JsonDocument.Parse(
            binding.Field.Convert is null
                ? Typed(binding.Target.Type, text)
                : JsonSerializer.Serialize(text));

        var value = ConvertValue(binding, input.RootElement);

        return value.ValueKind == JsonValueKind.String
            ? JsonSerializer.Serialize(value.GetString())
            : value.GetRawText();
    }

    /// <summary>Gets the JSON text of a customer value by the type of the SCIM attribute that holds it.</summary>
    private static string Typed(
        ScimAttributeType type,
        string text
    ) => type switch
    {
        ScimAttributeType.Boolean when text is "true" or "false" => text,
        ScimAttributeType.WholeNumber or ScimAttributeType.FractionalNumber when IsNumber(text) => text,
        _ => JsonSerializer.Serialize(text),
    };

    private static bool IsNumber(
        string text
    )
    {
        try
        {
            using var document = JsonDocument.Parse(text);

            return document.RootElement.ValueKind == JsonValueKind.Number;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Runs the read-back conversion of a field on a stored SCIM value.</summary>
    private static JsonNode? ConvertBack(
        Func<JsonElement, JsonElement> convertBack,
        JsonNode value
    )
    {
        JsonElement result;
        try
        {
            result = convertBack(JsonSerializer.SerializeToElement(value));
        }

        // WHY: Catch-all boundary around a host callback: any host failure becomes a server error without host detail,
        // while cancellation and out-of-memory keep their identity.
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            throw ReadBackFailed();
        }

        return result.ValueKind == JsonValueKind.Undefined
            ? throw ReadBackFailed()
            : JsonNode.Parse(JsonMarshal.GetRawUtf8Value(result));
    }

    private static ScimProtocolException ReadBackFailed() => new(
        ScimHttpStatusCodes.InternalServerError,
        null,
        "A field failed its registered read-back conversion.");
}
