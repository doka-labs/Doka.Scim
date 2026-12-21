namespace Doka.Scim.Protocol.Mapping;

public sealed partial class ScimProfileMap<TTarget>
{
    internal sealed record Source(
        string? Extension,
        string Root,
        string? Child,
        ScimAttributeDefinition Leaf,
        bool IsList,
        bool CollectionChild
    )
    {
        internal JsonElement Read(
            JsonElement resource
        )
        {
            var obj = Extension is null
                ? resource
                : Get(resource, Extension);

            var attribute = Get(obj, Root);
            if (Child is null)
            {
                return attribute;
            }

            if (!CollectionChild)
            {
                return Get(attribute, Child);
            }

            if (attribute.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                return default;
            }

            if (attribute.ValueKind != JsonValueKind.Array)
            {
                throw InvalidCollection();
            }

            List<JsonElement>? selected = null;
            foreach (var item in attribute.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw InvalidCollection();
                }

                var child = Get(item, Child);
                if (child.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    continue;
                }

                if (Leaf.MultiValued)
                {
                    if (child.ValueKind != JsonValueKind.Array)
                    {
                        throw InvalidCollection();
                    }

                    if (child.GetArrayLength() == 0)
                    {
                        continue;
                    }

                    foreach (var value in child.EnumerateArray())
                    {
                        ValidateScalar(value);
                    }
                }
                else
                {
                    ValidateScalar(child);
                }

                (selected ??= []).Add(child);
            }

            return selected is null
                ? default
                : JsonSerializer.SerializeToElement(selected);
        }

        private static void ValidateScalar(
            JsonElement value
        )
        {
            if (value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                throw InvalidCollection();
            }
        }

        private static ScimProtocolException InvalidCollection() => new(
            ScimHttpStatusCodes.BadRequest,
            ScimErrorKeywords.InvalidValue,
            "The mapped collection has an incompatible shape.");

        private static JsonElement Get(
            JsonElement obj,
            string name
        ) => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value)
            ? value
            : default;
    }

    internal sealed record Field(
        Source Source,
        string Destination,
        bool KeepOnRemoval,
        bool HasLocalOverride,
        Func<JsonElement, JsonElement> Compute,
        Action<TTarget, JsonElement> Set,
        Action<TTarget, JsonElement> ApplySource,
        Func<TTarget, bool> ApplyOverride,
        Action<JsonElement> Validate
    );
}
