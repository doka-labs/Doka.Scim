namespace Doka.Scim.Protocol.Patch;

internal sealed class ScimPatchOwners
{
    private readonly Dictionary<string, JsonObject> _current = new(StringComparer.Ordinal);
    private readonly Dictionary<JsonObject, string> _locations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<JsonObject, string> _original = new(ReferenceEqualityComparer.Instance);

    internal ScimPatchOwners(
        JsonObject root
    )
    {
        Refresh(root);
        foreach (var owner in _locations)
        {
            _original.Add(owner.Key, owner.Value);
        }
    }

    internal static bool RequiresTracking(
        ScimResourceTypeDefinition type
    )
    {
        foreach (var schema in type
            .Extensions
            .Select(item => item.Schema)
            .Prepend(type.BaseSchema))
        {
            var custom = !ScimStandardSchemas.Registry.TryResolveSchemaPrefix(schema.Id, out _);
            var work = new Stack<(ScimAttributeDefinition Attribute, bool Nested)>(
                schema.Attributes.Select(field => (field, false)));

            while (work.TryPop(out var item))
            {
                if (item.Nested
                    && (item.Attribute.IsPrivateInput
                        || (custom && item.Attribute.Mutability == ScimMutability.ReadOnly)))
                {
                    return true;
                }

                foreach (var child in item.Attribute.SubAttributes)
                {
                    work.Push((child, true));
                }
            }
        }

        return false;
    }

    internal void Refresh(
        JsonObject root
    )
    {
        _current.Clear();
        _locations.Clear();
        var pending = new Stack<(JsonNode Node, string Path)>();
        pending.Push((root, ""));
        while (pending.TryPop(out var current))
        {
            if (current.Node is JsonObject obj)
            {
                _current.Add(current.Path, obj);
                _locations.Add(obj, current.Path);
                foreach (var property in obj)
                {
                    if (property.Value is JsonObject or JsonArray)
                    {
                        var escaped = property
                            .Key
                            .Replace("~", "~0", StringComparison.Ordinal)
                            .Replace("/", "~1", StringComparison.Ordinal);

                        pending.Push((property.Value, current.Path + "/" + escaped));
                    }
                }
            }
            else if (current.Node is JsonArray array)
            {
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is { } element and (JsonObject or JsonArray))
                    {
                        pending.Push((element, current.Path + "/" + i.ToString(CultureInfo.InvariantCulture)));
                    }
                }
            }
        }
    }

    internal void Transfer(
        JsonObject previous,
        JsonObject next
    )
    {
        if (_original.Remove(previous, out var original))
        {
            _original[next] = original;
        }
    }

    internal JsonObject? Owner(
        string pointer
    ) => _current.GetValueOrDefault(Parent(pointer));

    internal string? Original(
        JsonObject owner,
        string pointer
    ) => _original.TryGetValue(owner, out var path)
        ? path + Last(pointer)
        : null;

    internal string? Current(
        JsonObject owner,
        string pointer
    ) => _locations.TryGetValue(owner, out var path)
        ? path + Last(pointer)
        : null;

    internal Dictionary<string, string> SurvivingParents()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in _original)
        {
            if (_locations.TryGetValue(pair.Key, out var current))
            {
                result.Add(pair.Value, current);
            }
        }

        return result;
    }

    private static string Parent(
        string pointer
    ) => pointer[..pointer.LastIndexOf('/')];

    private static string Last(
        string pointer
    ) => pointer[pointer.LastIndexOf('/')..];
}
