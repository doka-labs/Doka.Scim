namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Versioned, recipient-specific release of registered SCIM fields into a recipient's ordered durable
/// queue.</summary>
[PublicAPI]
public sealed class ScimDeliveryProfile
{
    private readonly ImmutableArray<Field> _fields;

    /// <summary>Validates an explicit field release. References and protected credentials never follow implicit
    /// traversal.</summary>
    public ScimDeliveryProfile(
        string tenant,
        string source,
        string target,
        string mapping,
        long generation,
        ScimResourceTypeDefinition type,
        IEnumerable<ScimFilterPath> fields,
        Func<ScimTargetOperation, JsonElement, IEnumerable<ScimTargetDependency>>? dependencies = null,
        Func<JsonElement, JsonElement, bool, ScimTargetImpact>? classify = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(mapping);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(fields);
        Tenant = tenant;
        Source = source;
        Target = target;
        Mapping = mapping;
        Generation = generation;
        Type = type;
        Dependencies = dependencies;
        Classify = classify ?? DefaultImpact;
        var bound = ImmutableArray.CreateBuilder<Field>();
        foreach (var path in fields)
        {
            var schema = path.ResolveSchema(type);
            if (schema is null
                || !type.TryResolveAttribute(schema.Id, path.Attribute, null, out var parent)
                || !type.TryResolveAttribute(schema.Id, path.Attribute, path.SubAttribute, out var attribute)
                || IsSecret(parent)
                || ContainsSecret(attribute))
            {
                throw new ArgumentException(
                    "Expected a declared ordinary field released to this recipient.",
                    nameof(fields));
            }

            var field = new Field(schema.Id, parent, attribute);
            if (bound.Any(other => other.Schema == field.Schema
                && other.Parent == parent
                && (other.Attribute == attribute || other.Attribute == parent || attribute == parent)))
            {
                throw new ArgumentException("Overlapping delivery fields.", nameof(fields));
            }

            bound.Add(field);
        }

        _fields = bound.ToImmutable();
    }

    /// <summary>Gets the authorized tenant.</summary>
    public string Tenant { get; }

    /// <summary>Gets the authorized source inventory.</summary>
    public string Source { get; }

    /// <summary>Gets the stable recipient identity.</summary>
    public string Target { get; }

    /// <summary>Gets the field ownership mapping identity.</summary>
    public string Mapping { get; }

    /// <summary>Gets the version of the active mapping.</summary>
    public long Generation { get; }

    /// <summary>Gets the selected resource type.</summary>
    public ScimResourceTypeDefinition Type { get; }

    internal Func<JsonElement, JsonElement, bool, ScimTargetImpact> Classify { get; }

    internal bool ReleasesGroupMembers => Type.BaseSchema.Id == ScimIdentitySchemas.Group.Id
        && _fields.Any(member
            => member.Schema == Type.BaseSchema.Id && member.Parent.Name == ScimAttributeNames.Members);

    internal Func<ScimTargetOperation, JsonElement, IEnumerable<ScimTargetDependency>>? Dependencies { get; }

    private ScimTargetImpact DefaultImpact(
        JsonElement previous,
        JsonElement current,
        bool deleted
    )
    {
        if (deleted)
        {
            return ScimTargetImpact.Retire;
        }

        // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _fields.Length; index++)
        {
            var member = _fields[index];
            if (member.Schema == ScimIdentitySchemas.User.Id
                && member.Parent.Name == ScimAttributeNames.Active
                && current.ValueKind == JsonValueKind.Object
                && current.TryGetProperty(member.Path, out var value)
                && value.ValueKind == JsonValueKind.False)
            {
                return ScimTargetImpact.Deactivate;
            }

            if (member.Schema == ScimIdentitySchemas.Group.Id
                && member.Parent.Name == ScimAttributeNames.Members
                && previous.ValueKind == JsonValueKind.Object
                && previous.TryGetProperty(member.Path, out var before)
                && before.ValueKind == JsonValueKind.Array)
            {
                var kept = current.TryGetProperty(member.Path, out var after) && after.ValueKind == JsonValueKind.Array
                    ? after
                        .EnumerateArray()
                        .Select(Identity)
                        .ToHashSet(StringComparer.Ordinal)
                    : [];

                if (before
                    .EnumerateArray()
                    .Any(item => !kept.Contains(Identity(item))))
                {
                    return ScimTargetImpact.Revoke;
                }
            }
        }

        return ScimTargetImpact.Ordinary;
    }

    private static string Identity(
        JsonElement item
    ) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(ScimAttributeNames.Value, out var id)
        ? id.GetRawText()
        : item.GetRawText();

    internal static string DestinationKey(
        string tenant,
        string source,
        string target
    ) => ScimIdentityReservation.KeyFor(tenant, source, target);

    internal static string StreamKey(
        string destination,
        string mapping,
        string type,
        string id
    ) => ScimIdentityReservation.KeyFor(destination, mapping, ScimIdentityReservation.KeyFor(type, "resource", id));

    private static JsonElement Extension(
        JsonElement resource,
        string schema
    ) => resource.TryGetProperty(schema, out var extension)
        ? extension
        : default;

    internal JsonElement Project(
        JsonElement resource
    )
    {
        var payload = new JsonObject();

        // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _fields.Length; index++)
        {
            var field = _fields[index];
            var section = field.Schema == Type.BaseSchema.Id
                ? resource
                : Extension(resource, field.Schema);

            var value = section.ValueKind == JsonValueKind.Object
                && section.TryGetProperty(field.Parent.Name, out var parent)
                    ? parent
                    : default;

            payload[field.Path] = field.Project(value);
        }

        return JsonSerializer.SerializeToElement(payload);
    }

    private static bool IsSecret(
        ScimAttributeDefinition attribute
    ) => attribute.RequiresProtectedStorage
        || attribute.Mutability == ScimMutability.WriteOnly
        || attribute.Returned == ScimReturned.Never;

    private static bool ContainsSecret(
        ScimAttributeDefinition attribute
    )
    {
        var pending = new Stack<ScimAttributeDefinition>();
        pending.Push(attribute);
        while (pending.TryPop(out var next))
        {
            if (IsSecret(next))
            {
                return true;
            }

            foreach (var child in next.SubAttributes)
            {
                pending.Push(child);
            }
        }

        return false;
    }

    private static JsonNode? Child(
        JsonElement member,
        string child
    ) => member.ValueKind == JsonValueKind.Object && member.TryGetProperty(child, out var value)
        ? Copy(value)
        : null;

    private static JsonNode? Copy(
        JsonElement value
    ) => value.ValueKind == JsonValueKind.Undefined
        ? null
        : JsonNode.Parse(value.GetRawText());

    private sealed record Field(
        string Schema,
        ScimAttributeDefinition Parent,
        ScimAttributeDefinition Attribute
    )
    {
        internal string Path { get; } = Schema
            + ":"
            + Parent.Name
            + (Parent == Attribute
                ? string.Empty
                : "." + Attribute.Name);

        internal JsonNode? Project(
            JsonElement value
        )
        {
            if (Parent == Attribute)
            {
                return Copy(value);
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                return Child(value, Attribute.Name);
            }

            var entries = new JsonArray();
            foreach (var entry in value.EnumerateArray())
            {
                entries.Add(Child(entry, Attribute.Name));
            }

            return entries;
        }
    }
}
