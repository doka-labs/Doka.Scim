namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimJournalCapture
{
    internal static (string Paths, string? Values) Read(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimJournalPolicy policy,
        JsonElement before,
        JsonElement after,
        IReadOnlyList<string> protectedChanges
    )
    {
        var collector = new Collector(scope, type, policy);
        collector.ReadSchema(type.BaseSchema, before, after, true);
        foreach (var ext in type.Extensions)
        {
            collector.ReadSchema(ext.Schema, Member(before, ext.Schema.Id), Member(after, ext.Schema.Id), false);
        }

        collector.Paths.AddRange(protectedChanges);

        return (string.Join(' ', collector.Paths.Distinct(StringComparer.Ordinal)), collector.Values.Count == 0
            ? null
            : JsonSerializer.Serialize(collector.Values));
    }

    private static bool SameChild(
        JsonElement left,
        JsonElement right,
        string name
    )
    {
        if (left.ValueKind != JsonValueKind.Array
            && right.ValueKind != JsonValueKind.Array)
        {
            return Equal(Member(left, name), Member(right, name));
        }

        if (left.ValueKind != JsonValueKind.Array
            || right.ValueKind != JsonValueKind.Array
            || left.GetArrayLength() != right.GetArrayLength())
        {
            return !HasChild(left, name) && !HasChild(right, name);
        }

        // WHY: A missing list member occupies a null position; an entirely absent column has no value.
        var leftAssigned = false;
        var rightAssigned = false;
        var other = right.EnumerateArray();
        foreach (var item in left.EnumerateArray())
        {
            other.MoveNext();
            var prior = Member(item, name);
            var next = Member(other.Current, name);
            leftAssigned |= prior.ValueKind != JsonValueKind.Undefined;
            rightAssigned |= next.ValueKind != JsonValueKind.Undefined;
            if (prior.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
                && next.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                continue;
            }

            if (!Equal(prior, next))
            {
                return false;
            }
        }

        return leftAssigned == rightAssigned;
    }

    private static bool HasChild(
        JsonElement value,
        string name
    )
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return Member(value, name)
                    .ValueKind
                != JsonValueKind.Undefined;
        }

        foreach (var item in value.EnumerateArray())
        {
            if (Member(item, name)
                    .ValueKind
                != JsonValueKind.Undefined)
            {
                return true;
            }
        }

        return false;
    }

    private static JsonElement Child(
        JsonElement value,
        string name
    )
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return Member(value, name);
        }

        var children = value
            .EnumerateArray()
            .Select(item => Member(item, name))
            .ToArray();

        return children.All(item => item.ValueKind == JsonValueKind.Undefined)
            ? default
            : JsonSerializer.SerializeToElement(
                children.Select(item => item.ValueKind == JsonValueKind.Undefined
                    ? (JsonElement?)null
                    : item));
    }

    private static IEnumerable<string> Names(
        JsonElement obj
    ) => obj.ValueKind == JsonValueKind.Object
        ? obj
            .EnumerateObject()
            .Select(member => member.Name)
        : [];

    private static JsonElement Member(
        JsonElement obj,
        string name
    ) => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var member)
        ? member
        : default;

    private static bool Equal(
        JsonElement left,
        JsonElement right
    ) => left.ValueKind == JsonValueKind.Undefined || right.ValueKind == JsonValueKind.Undefined
        ? left.ValueKind == right.ValueKind
        : JsonElement.DeepEquals(left, right);

    /// <summary>Collects the changed paths of one write and the old and new values the policy captures.</summary>
    private readonly struct Collector
    {
        private readonly ScimJournalPolicy _policy;
        private readonly ScimProvisioningScope _scope;
        private readonly ScimResourceTypeDefinition _type;

        public Collector(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimJournalPolicy policy
        )
        {
            _scope = scope;
            _type = type;
            _policy = policy;
            Paths = [];
            Values = new Dictionary<string, ScimJournalValues>(StringComparer.Ordinal);
        }

        public List<string> Paths { get; }

        public Dictionary<string, ScimJournalValues> Values { get; }

        public void ReadSchema(
            ScimSchemaDefinition schema,
            JsonElement left,
            JsonElement right,
            bool root
        )
        {
            var names = Names(right)
                .Concat(Names(left))
                .Distinct(StringComparer.Ordinal);

            foreach (var name in names)
            {
                if (root && name is ScimAttributeNames.Meta or ScimAttributeNames.Id or ScimAttributeNames.Schemas)
                {
                    continue;
                }

                var old = Member(left, name);
                var next = Member(right, name);
                if (Equal(old, next))
                {
                    continue;
                }

                if (!schema.TryGetAttribute(name, out var field)
                    && !(root
                        && name == ScimAttributeNames.ExternalId
                        && _type.TryResolveAttribute(null, name, null, out field)))
                {
                    if (ScimDeviceSchemas.TryGetBlePairingMethod(schema, name, out var pairing))
                    {
                        ReadSchema(pairing, old, next, false);
                    }

                    continue;
                }

                var path = root
                    ? name
                    : schema.Id + ":" + name;

                Paths.Add(path);
                if (field.Type != ScimAttributeType.Complex)
                {
                    if (CanCapture(schema, field, name))
                    {
                        Capture(path, old, next);
                    }

                    continue;
                }

                ReadChildren(schema, field, name, path, old, next);
            }
        }

        private void ReadChildren(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition field,
            string name,
            string path,
            JsonElement old,
            JsonElement next
        )
        {
            foreach (var child in field.SubAttributes)
            {
                if (SameChild(old, next, child.Name))
                {
                    continue;
                }

                var leaf = path + "." + child.Name;
                Paths.Add(leaf);
                if (!field.RequiresProtectedStorage
                    && CanCapture(schema, child, name + "." + child.Name))
                {
                    Capture(leaf, Child(old, child.Name), Child(next, child.Name));
                }
            }
        }

        private bool CanCapture(
            ScimSchemaDefinition schema,
            ScimAttributeDefinition field,
            string local
        ) => !field.RequiresProtectedStorage
            && field.Type != ScimAttributeType.Complex
            && _policy.CaptureValue(_scope, _type, schema.Id, local);

        private void Capture(
            string canonical,
            JsonElement old,
            JsonElement next
        ) => Values.Add(
            canonical,
            new ScimJournalValues(
                old.ValueKind == JsonValueKind.Undefined
                    ? null
                    : old.Clone(),
                next.ValueKind == JsonValueKind.Undefined
                    ? null
                    : next.Clone()));
    }
}
