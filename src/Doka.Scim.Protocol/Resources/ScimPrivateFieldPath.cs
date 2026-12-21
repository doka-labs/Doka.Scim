namespace Doka.Scim.Protocol.Resources;

/// <summary>A schema-bound location for a private input in a concrete SCIM resource.</summary>
[PublicAPI]
public sealed class ScimPrivateFieldPath
{
    private readonly string[] _segments;

    private ScimPrivateFieldPath(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field,
        string path,
        string[] segments
    )
    {
        Schema = schema;
        Field = field;
        AttributePath = path;
        _segments = segments;
    }

    /// <summary>Gets the declaring schema.</summary>
    public ScimSchemaDefinition Schema { get; }

    /// <summary>Gets the concrete attribute descriptor.</summary>
    public ScimAttributeDefinition Field { get; }

    /// <summary>Gets the canonical dotted descriptor path without array positions.</summary>
    public string AttributePath { get; }

    /// <summary>Checks whether the ordinary representation still contains this private field's owning object.</summary>
    public bool HasOwner(
        JsonElement document
    )
    {
        var current = document;
        foreach (var segment in _segments.AsSpan(0, _segments.Length - 1))
        {
            if (current.ValueKind == JsonValueKind.Object)
            {
                if (!current.TryGetProperty(segment, out current))
                {
                    return false;
                }
            }
            else if (current.ValueKind == JsonValueKind.Array
                && ScimJsonInput.TryParseArrayIndex(segment, out var position)
                && position < current.GetArrayLength())
            {
                current = current[position];
            }
            else
            {
                return false;
            }
        }

        return current.ValueKind == JsonValueKind.Object;
    }

    /// <summary>Checks all qualified write grants, including children of a protected complex value.</summary>
    public void Authorize(
        Func<string, string, bool> canWrite,
        JsonElement value
    )
    {
        ArgumentNullException.ThrowIfNull(canWrite);
        var path = AttributePath;
        for (var end = path.IndexOf('.', StringComparison.Ordinal); end >= 0; end = path.IndexOf('.', end + 1))
        {
            Demand(path[..end]);
        }

        var pending = new Stack<(ScimAttributeDefinition Field, string Name, JsonElement Value)>();
        pending.Push((Field, path, value));
        while (pending.TryPop(out var item))
        {
            Demand(item.Name);
            if (item.Field.Type != ScimAttributeType.Complex)
            {
                continue;
            }

            if (item.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in item.Value.EnumerateArray())
                {
                    AddChildren(element, item.Field, item.Name);
                }
            }
            else
            {
                AddChildren(item.Value, item.Field, item.Name);
            }
        }

        void AddChildren(
            JsonElement obj,
            ScimAttributeDefinition parent,
            string name
        )
        {
            if (obj.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var property in obj.EnumerateObject())
            {
                if (parent.TryGetSubAttribute(property.Name, out var child)
                    && child.Mutability != ScimMutability.ReadOnly)
                {
                    pending.Push((child, name + "." + child.Name, property.Value));
                }
            }
        }

        void Demand(
            string name
        )
        {
            if (!canWrite(Schema.Id, name))
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Private attribute write denied.");
            }
        }
    }

    internal void AuthorizeChanges(
        Func<string, string, bool> canWrite,
        JsonElement before,
        JsonElement after,
        ScimFilterEvaluator? evaluator = null,
        int?[]? retainedListOwners = null
    )
    {
        Authorize(canWrite, default);
        var pending = new Stack<(ScimAttributeDefinition Field, string Path, JsonElement Before, JsonElement After)>();
        pending.Push((Field, AttributePath, before, after));
        while (pending.TryPop(out var item))
        {
            if (item.Field.SubAttributes.IsEmpty)
            {
                continue;
            }

            foreach (var owner in ScimFieldWriteAuthorization.Owners(
                item.Field,
                item.Before,
                item.After,
                evaluator ??= new ScimFilterEvaluator(),
                null,
                string.Empty,
                item.Path == AttributePath
                    ? retainedListOwners
                    : null))
            {
                foreach (var child in item.Field.SubAttributes)
                {
                    if (child.Mutability == ScimMutability.ReadOnly)
                    {
                        continue;
                    }

                    var prior = Member(owner.Before, child.Name);
                    var next = Member(owner.After, child.Name);
                    if (prior.ValueKind == next.ValueKind
                        && (prior.ValueKind == JsonValueKind.Undefined || JsonElement.DeepEquals(prior, next)))
                    {
                        continue;
                    }

                    var path = item.Path + "." + child.Name;
                    if (!canWrite(Schema.Id, path))
                    {
                        throw new ScimProtocolException(
                            ScimHttpStatusCodes.Forbidden,
                            null,
                            "Private attribute write denied.");
                    }

                    if (child.Type == ScimAttributeType.Complex)
                    {
                        pending.Push((child, path, prior, next));
                    }
                }
            }
        }

        static JsonElement Member(
            JsonElement value,
            string name
        ) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var member)
            ? member
            : default;
    }

    /// <summary>
    ///     Resolves a canonical JSON Pointer against registered write-only and writable never-returned fields.
    /// </summary>
    public static ScimPrivateFieldPath Bind(
        ScimResourceTypeDefinition type,
        string location
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(location);

        return Bind(type, location, false);
    }

    internal static ScimPrivateFieldPath BindStored(
        ScimResourceTypeDefinition type,
        string location
    ) => Bind(type, location, true);

    private static ScimPrivateFieldPath Bind(
        ScimResourceTypeDefinition type,
        string location,
        bool stored
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrEmpty(location);
        if (!location.StartsWith('/'))
        {
            throw Invalid();
        }

        var segments = location[1..]
            .Split('/')
            .Select(segment => segment
                .Replace("~1", "/", StringComparison.Ordinal)
                .Replace("~0", "~", StringComparison.Ordinal))
            .ToArray();

        var extension = type.Extensions.FirstOrDefault(e => e.Schema.Id == segments[0]);
        var schema = extension?.Schema ?? type.BaseSchema;
        var index = extension is null
            ? 0
            : 1;

        if (index >= segments.Length
            || !schema.TryGetAttribute(segments[index++], out var field))
        {
            throw Invalid();
        }

        var name = field.Name;
        while (index < segments.Length)
        {
            if (field.MultiValued
                && (!ScimJsonInput.TryParseArrayIndex(segments[index++], out _) || index == segments.Length))
            {
                throw Invalid();
            }

            if (!field.TryGetSubAttribute(segments[index++], out var child))
            {
                throw Invalid();
            }

            name += "." + child.Name;
            field = child;
        }

        if (!field.IsPrivateInput
            && !(stored && field is { Returned: ScimReturned.Never, Mutability: ScimMutability.ReadOnly }))
        {
            throw Invalid();
        }

        return new ScimPrivateFieldPath(schema, field, name, segments);
    }

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidPath,
        "Invalid private attribute location.");
}
