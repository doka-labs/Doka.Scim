namespace Doka.Scim.Protocol.Patch;

public static partial class ScimPatchParser
{
    private static ImmutableArray<ScimPatchAssignment> ObjectAssignments(
        JsonElement value,
        ScimResourceTypeDefinition resource,
        ScimCompatibilityProfile profile,
        ScimFilterLimits limits
    )
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw InvalidValue();
        }

        var result = ImmutableArray.CreateBuilder<ScimPatchAssignment>();
        Dictionary<(string SchemaId, string Parent), HashSet<string>> destinations = [];
        foreach (var field in Properties(value, StringComparer.Ordinal))
        {
            var extension = resource.FindExtensionObject(field.Key);
            if (extension is null)
            {
                Assign(field.Key, field.Value);
                continue;
            }

            if (field.Value.ValueKind != JsonValueKind.Object)
            {
                throw InvalidValue();
            }

            foreach (var nested in Properties(field.Value))
            {
                if (ScimDeviceSchemas.TryGetBlePairingMethod(extension, nested.Key, out var method))
                {
                    if (nested.Value.ValueKind != JsonValueKind.Object)
                    {
                        throw InvalidValue();
                    }

                    foreach (var member in Properties(nested.Value))
                    {
                        Assign(member.Key, member.Value, method.Id, declaresPairingObject: true);
                    }
                }
                else
                {
                    Assign(nested.Key, nested.Value, extension.Id);
                }
            }
        }

        return result.ToImmutable();

        void Assign(
            string key,
            JsonElement incoming,
            string? enclosingSchema = null,
            bool declaresPairingObject = false
        )
        {
            if (enclosingSchema is not null)
            {
                if (key.Contains(':'))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidPath,
                        "Expected a local attribute path inside the schema object.");
                }

                key = enclosingSchema + ":" + key;
            }

            var target = ScimPatchPathResolver.Resolve(key, resource, limits, false);
            var identity = (target.SchemaId, target.Parent.Name);
            if (!destinations.TryGetValue(identity, out var names))
            {
                names = new HashSet<string>(StringComparer.Ordinal);
                destinations.Add(identity, names);
            }

            var child = target.Child?.Name ?? string.Empty;
            if (names.Contains(child))
            {
                throw ScimJsonInput.Duplicate();
            }

            if ((names.Count > 0 && child.Length == 0)
                || names.Contains(string.Empty))
            {
                throw InvalidValue();
            }

            names.Add(child);
            result.Add(new ScimPatchAssignment(target, Normalize(target, incoming, profile), declaresPairingObject));
        }
    }

    private static JsonElement Normalize(
        ScimPatchPath path,
        JsonElement value,
        ScimCompatibilityProfile profile
    )
    {
        if (value.ValueKind == JsonValueKind.Undefined)
        {
            throw InvalidValue();
        }

        if (profile == ScimCompatibilityProfile.Entra
            && IsWhole(path, ScimIdentitySchemas.EnterpriseUser, ScimAttributeNames.Manager))
        {
            value = ScimEntraManagerForm.ReadValue(value);
        }

        var destination = path.Child ?? path.Parent;
        if (path.Selector is not null
            && destination.MultiValued
            && destination.Type != ScimAttributeType.Complex
            && (path.Child is null || path.SelectsChildElements)
            && value.ValueKind != JsonValueKind.Null
            && !ScimPrimitiveValue.IsValid(destination, value))
        {
            throw InvalidValue();
        }

        if (!IsWhole(path, ScimIdentitySchemas.User, ScimAttributeNames.Active)
            || value.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null)
        {
            return value.Clone();
        }

        if (profile == ScimCompatibilityProfile.Entra
            && value.ValueKind == JsonValueKind.String)
        {
            var token = value.GetRequiredString();
            if (Matches(token, "true")
                || Matches(token, "false"))
            {
                return JsonSerializer.SerializeToElement(Matches(token, "true"));
            }
        }

        throw InvalidValue();
    }

    private static ImmutableArray<string> MemberIds(
        JsonElement value
    )
    {
        if (value.ValueKind != JsonValueKind.Array
            || value.GetArrayLength() == 0)
        {
            throw InvalidValue();
        }

        var ids = ImmutableArray.CreateBuilder<string>(value.GetArrayLength());
        foreach (var element in value.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw InvalidValue();
            }

            var member = Properties(element);
            var id = member.GetValueOrDefault(ScimAttributeNames.Value);
            if (id.ValueKind != JsonValueKind.String
                || id.GetString() is not { Length: > 0 } identifier)
            {
                throw InvalidValue();
            }

            // WHY: Entra sends a null reference with the ID. An additional constraint cannot safely be discarded.
            if (member.Any(field
                => !Matches(field.Key, ScimAttributeNames.Value)
                && !(Matches(field.Key, ScimAttributeNames.Ref) && field.Value.ValueKind == JsonValueKind.Null)))
            {
                throw InvalidValue();
            }

            ids.Add(identifier);
        }

        return ids.MoveToImmutable();
    }

    private static bool IsWhole(
        ScimPatchPath path,
        ScimSchemaDefinition schema,
        string name
    ) => path.Selector is null
        && path.Child is null
        && path.SchemaId.Equals(schema.Id, StringComparison.OrdinalIgnoreCase)
        && path.Parent.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, JsonElement> Properties(
        JsonElement element,
        StringComparer? comparer = null
    )
    {
        if (TryProperties(element, comparer, out var result, out var repeated))
        {
            return result;
        }

        throw repeated
            ? ScimJsonInput.Duplicate()
            : Syntax();
    }

    private static bool TryProperties(
        JsonElement element,
        StringComparer? comparer,
        out Dictionary<string, JsonElement> fields,
        out bool repeated
    )
    {
        fields = new Dictionary<string, JsonElement>(comparer ?? StringComparer.OrdinalIgnoreCase);
        repeated = false;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var field in element.EnumerateObject())
        {
            if (!fields.TryAdd(field.Name, field.Value))
            {
                repeated = true;

                return false;
            }
        }

        return true;
    }

    private static bool Matches(
        string token,
        string expected
    ) => token.Length == expected.Length
        && token
            .AsSpan()
            .IndexOfAnyExceptInRange((char)0, (char)127)
        < 0
        && string.Equals(token, expected, StringComparison.OrdinalIgnoreCase);
}
