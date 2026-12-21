namespace Doka.Scim.Protocol.Resources;

/// <summary>Immutable host policy for attributes omitted by a specifically authorized client on PUT.</summary>
[PublicAPI]
public sealed class ScimPutPolicy
{
    private readonly ImmutableArray<Rule> _rules;
    private readonly ScimResourceTypeDefinition _type;

    /// <summary>Compiles named preserve or default rules against the registered resource schema.</summary>
    public ScimPutPolicy(
        ScimResourceTypeDefinition resourceType,
        string generation,
        IEnumerable<ScimPutRule> rules
    )
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentException.ThrowIfNullOrWhiteSpace(generation);
        ArgumentNullException.ThrowIfNull(rules);
        _type = resourceType;
        Generation = generation;
        var compiled = ImmutableArray.CreateBuilder<Rule>();
        HashSet<(string, string, string?)> paths = [];
        foreach (var rule in rules)
        {
            ArgumentNullException.ThrowIfNull(rule);
            var schema = rule.SchemaId == resourceType.BaseSchema.Id
                ? resourceType.BaseSchema
                : resourceType.Extensions.FirstOrDefault(e => e.Schema.Id == rule.SchemaId)
                    ?.Schema;

            var parts = rule.Attribute.Split('.');
            var child = parts.Length == 2
                ? parts[1]
                : null;

            if (schema is null
                || parts.Length > 2
                || !resourceType.TryResolveAttribute(schema.Id, parts[0], null, out var parent)
                || !resourceType.TryResolveAttribute(schema.Id, parts[0], child, out var field)
                || parent.Mutability != ScimMutability.ReadWrite
                || field.Mutability != ScimMutability.ReadWrite
                || field.Required
                || parent.Name == ScimAttributeNames.Schemas
                || (child is not null && parent.MultiValued))
            {
                throw new ArgumentException(
                    "Expected an optional read-write field with an unambiguous owner.",
                    nameof(rules));
            }

            var path = (schema.Id, parent.Name, child is null
                ? null
                : field.Name);

            if (!paths.Add(path)
                || paths.Any(other
                    => other.Item1 == path.Id
                    && other.Item2 == path.Name
                    && other.Item3 != path.Item3
                    && (other.Item3 is null || path.Item3 is null)))
            {
                throw new ArgumentException("Conflicting PUT omission rules.", nameof(rules));
            }

            JsonElement? value;
            try
            {
                value = rule.DefaultValue is { } supplied
                    ? ScimResourceInputValidator.ValidateDefault(resourceType, schema, field, supplied)
                    : null;
            }
            catch (Exception error) when (error is ScimProtocolException or ArgumentException)
            {
                // WHY: The validator reports a client fault; a rejected default is a host configuration fault
                // and must not reach the client as its own invalid request.
                throw new ArgumentException(
                    "Expected a default value that its attribute accepts from a client.",
                    nameof(rules),
                    error);
            }

            compiled.Add(new Rule(schema.Id, parent.Name, path.Item3, value, field.IsPrivateInput));
        }

        _rules = compiled.ToImmutable();
    }

    /// <summary>Gets the host's immutable configuration version.</summary>
    public string Generation { get; }

    /// <summary>Checks an omission against a named, explicitly configured private-field preservation rule.</summary>
    public bool PreservesOmittedPrivate(
        ScimResourceTypeDefinition type,
        string schemaId,
        string attributePath
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(schemaId);
        ArgumentNullException.ThrowIfNull(attributePath);

        return ReferenceEquals(type, _type)
            && _rules.Any(rule => rule is { IsPrivate: true, Default: null }
                && rule.Schema == schemaId
                && attributePath
                == (rule.Child is null
                    ? rule.Parent
                    : rule.Parent + "." + rule.Child));
    }

    internal void Apply(
        ScimResourceTypeDefinition type,
        JsonElement current,
        JsonObject result,
        ImmutableArray<ScimWriteOnlyInput>.Builder privateInputs,
        ICollection<string>? applied
    )
    {
        if (!ReferenceEquals(type, _type))
        {
            return;
        }

        foreach (var rule in _rules)
        {
            ApplyRule(rule, type, current, result, privateInputs, applied);
        }
    }

    private static void ApplyRule(
        Rule rule,
        ScimResourceTypeDefinition type,
        JsonElement current,
        JsonObject result,
        ImmutableArray<ScimWriteOnlyInput>.Builder privateInputs,
        ICollection<string>? applied
    )
    {
        var extension = rule.Schema != type.BaseSchema.Id;
        var target = extension
            ? result[rule.Schema] as JsonObject ?? []
            : result;

        var section = extension
            ? Get(current, rule.Schema)
            : current;

        var container = target;
        var field = rule.Parent;
        if (rule.Child is { } child)
        {
            if (target.TryGetPropertyValue(rule.Parent, out var parent)
                && parent is not JsonObject)
            {
                return;
            }

            container = parent?.AsObject() ?? [];
            section = Get(section, rule.Parent);
            field = child;
        }

        if (container.ContainsKey(field))
        {
            return;
        }

        var source = rule.Default ?? Get(section, field);
        if (source.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return;
        }

        if (rule.IsPrivate)
        {
            var location = PrivateLocation(rule, extension);
            if (privateInputs.Any(item => item.Path == location))
            {
                return;
            }

            privateInputs.Add(new ScimWriteOnlyInput(location, source));
        }
        else
        {
            container[field] = source.Deserialize<JsonNode>();
        }

        applied?.Add(
            (extension
                ? rule.Schema + ":"
                : "")
            + rule.Parent
            + (rule.Child is null
                ? ""
                : "." + rule.Child));

        Attach(rule, extension, result, target, container);
    }

    private static string PrivateLocation(
        Rule rule,
        bool extension
    )
    {
        var prefix = extension
            ? "/"
            + rule
                .Schema
                .Replace("~", "~0", StringComparison.Ordinal)
                .Replace("/", "~1", StringComparison.Ordinal)
            : "";

        return prefix
            + "/"
            + rule.Parent
            + (rule.Child is null
                ? ""
                : "/" + rule.Child);
    }

    /// <summary>Links a newly created parent object and extension container into the result.</summary>
    private static void Attach(
        Rule rule,
        bool extension,
        JsonObject result,
        JsonObject target,
        JsonObject container
    )
    {
        if (!ReferenceEquals(container, target)
            && target[rule.Parent] is null)
        {
            target[rule.Parent] = container;
        }

        if (!extension
            || result[rule.Schema] is not null)
        {
            return;
        }

        result[rule.Schema] = target;
        var schemas = result[ScimAttributeNames.Schemas]
                ?.AsArray()
            ?? throw new InvalidOperationException("A bound resource declares its schemas.");

        if (schemas.All(entry => entry?.GetValue<string>() != rule.Schema))
        {
            schemas.Add(rule.Schema);
        }
    }

    private static JsonElement Get(
        JsonElement obj,
        string name
    ) => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value)
        ? value
        : default;

    private sealed record Rule(
        string Schema,
        string Parent,
        string? Child,
        JsonElement? Default,
        bool IsPrivate
    );
}
