using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;

namespace Doka.Scim.Protocol.Mapping;

internal static class ScimCollectionElementType
{
    internal static bool Accepts(
        Type element,
        ScimAttributeDefinition field
    )
    {
        var array = field.MultiValued;
        while (true)
        {
            element = Nullable.GetUnderlyingType(element) ?? element;
            if (element.IsDefined(typeof(JsonConverterAttribute), inherit: false))
            {
                return true;
            }

            var contract = JsonSerializerOptions.Default.GetTypeInfo(element);
            if (contract.Kind == JsonTypeInfoKind.Enumerable)
            {
                if (!array)
                {
                    return false;
                }

                if (contract.ElementType is not { } item)
                {
                    return true;
                }

                element = item;
                array = false;
                continue;
            }

            // WHY: Custom and unconstrained converters may have no provable JSON type restriction.
            if (contract.GetJsonSchemaAsNode() is not JsonObject schema
                || schema["type"] is not { } declared)
            {
                return true;
            }

            bool Matches(
                string? token
            ) => array
                ? token == "array"
                : field.Type switch
                {
                    ScimAttributeType.Boolean => token == "boolean",
                    ScimAttributeType.WholeNumber => token is "integer" or "number",
                    ScimAttributeType.FractionalNumber => token == "number",
                    _ => token == "string",
                };

            return declared is JsonArray alternatives
                ? alternatives.Any(option => Matches((string?)option))
                : Matches((string?)declared);
        }
    }
}
