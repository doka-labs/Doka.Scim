namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Resolves membership identities within a trusted SCIM inventory.</summary>
[PublicAPI]
public static class ScimMembershipTarget
{
    /// <summary>Identifies the membership field supplied by the declared base schema.</summary>
    public static string? FieldForSchema(
        string schemaId
    )
    {
        ArgumentNullException.ThrowIfNull(schemaId);

        return schemaId switch
        {
            var id when id == ScimIdentitySchemas.Group.Id => ScimAttributeNames.Members,
            var id when id == ScimIdentitySchemas.User.Id
                || id == ScimDeviceSchemas.Device.Id
                || id == ScimDeviceSchemas.EndpointApp.Id => ScimAttributeNames.Groups,
            _ => null,
        };
    }

    /// <summary>Removes unauthorized membership targets before resource projection and event disclosure.</summary>
    public static void Restrict(
        JsonObject resource,
        ScimResourceTypeDefinition type,
        ScimProvisioningScope scope
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(scope);

        Restrict(resource, type, scope, null);
    }

    internal static JsonObject ReadDocument(
        JsonElement snapshot,
        ScimResourceTypeDefinition type,
        ScimProvisioningScope scope
    )
    {
        var document = JsonObject.Create(snapshot)
            ?? throw new InvalidOperationException("Expected a resource object.");

        Restrict(document, type, scope, snapshot);

        return document;
    }

    private static void Restrict(
        JsonObject resource,
        ScimResourceTypeDefinition type,
        ScimProvisioningScope scope,
        JsonElement? snapshot
    )
    {
        if (scope.RelatedIds is not { } allowed)
        {
            return;
        }

        var path = FieldForSchema(type.BaseSchema.Id);
        if (path is null)
        {
            return;
        }

        string? actualName = null;
        foreach (var field in resource)
        {
            if (!string.Equals(field.Key, path, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (actualName is not null)
            {
                throw Invalid();
            }

            actualName = field.Key;
        }

        if (actualName is null
            || resource[actualName] is null)
        {
            return;
        }

        if (resource[actualName] is not JsonArray members)
        {
            throw Invalid();
        }

        bool IsAllowed(
            JsonElement member
        ) => member.ValueKind == JsonValueKind.Object
            && ReadIdentity(scope, member, path == ScimAttributeNames.Members)
                .Id is { } id
            && allowed.Contains(id);

        if (snapshot is { } original)
        {
            var selected = new JsonArray();
            foreach (var member in original
                .GetProperty(actualName)
                .EnumerateArray())
            {
                if (IsAllowed(member))
                {
                    selected.Add(JsonObject.Create(member));
                }
            }

            if (selected.Count == 0)
            {
                resource.Remove(actualName);
            }
            else
            {
                resource[actualName] = selected;
            }

            return;
        }

        members.RemoveAll(node
            => node is not JsonObject member || !IsAllowed(JsonSerializer.SerializeToElement(member)));

        if (members.Count == 0)
        {
            resource.Remove(actualName);
        }
    }

    /// <summary>Resolves the optional value and reference, requiring both to agree when supplied.</summary>
    public static string? GetId(
        ScimProvisioningScope scope,
        JsonElement member
    )
    {
        ArgumentNullException.ThrowIfNull(scope);

        return ReadIdentity(scope, member, true)
            .Id;
    }

    internal static (string? Id, string? Value, string? Reference, string? Type) ReadIdentity(
        ScimProvisioningScope scope,
        JsonElement member,
        bool resourceType
    )
    {
        JsonElement idField = default, referenceField = default, typeField = default;
        foreach (var field in member.EnumerateObject())
        {
            var name = field.Name;
            if (string.Equals(name, ScimAttributeNames.Value, StringComparison.OrdinalIgnoreCase))
            {
                Assign(ref idField, field.Value);
            }
            else if (string.Equals(name, ScimAttributeNames.Ref, StringComparison.OrdinalIgnoreCase))
            {
                Assign(ref referenceField, field.Value);
            }
            else if (resourceType && string.Equals(name, ScimAttributeNames.Type, StringComparison.OrdinalIgnoreCase))
            {
                Assign(ref typeField, field.Value);
            }
        }

        var value = Text(idField);
        var reference = Text(referenceField);
        var type = Text(typeField);
        var fromRef = reference is null
            ? default
            : Resolve(scope, reference);

        if (value is { Length: 0 }
            || (fromRef.Id is not null && value is not null && value != fromRef.Id)
            || (type is not null && fromRef.Type is not null && !MatchesMemberType(scope, type, fromRef.Type)))
        {
            throw Invalid();
        }

        return (value ?? fromRef.Id, value, reference, type);
    }

    internal static bool MatchesMemberType(
        ScimProvisioningScope scope,
        string supplied,
        string expected,
        bool caseExact = false
    )
    {
        if (supplied == expected)
        {
            return true;
        }

        if (caseExact || !string.Equals(supplied, expected, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // WHY: A case-insensitive members.type spelling can identify only one registered target.
        return scope.MembershipTypes.All(type => type.Name == expected
            || !string.Equals(type.Name, supplied, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Resolves a membership reference relative to the trusted service base.</summary>
    public static (string? Type, string? Id) Resolve(
        ScimProvisioningScope scope,
        string text
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(text);
        if (text
                .AsSpan()
                .IndexOfAny('\\', '?', '#')
            >= 0
            || text.StartsWith("//", StringComparison.Ordinal)
            || !ScimReferenceUri.TryParse(text, out var parsed)
            || !ScimReferenceUri.IsHttpTarget(parsed))
        {
            throw Invalid();
        }

        var path = text;
        if (scope.ServiceBase is { } serviceBase)
        {
            if (!Uri.TryCreate(serviceBase, parsed, out var url)
                || url.GetLeftPart(UriPartial.Authority) != serviceBase.GetLeftPart(UriPartial.Authority))
            {
                throw Invalid();
            }

            var prefix = ScimServiceBase.ReferenceRoot(serviceBase);

            var absolutePath = ScimReferenceUri.NormalizePathEscapes(url.AbsolutePath);
            if (!absolutePath.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw Invalid();
            }

            path = absolutePath[prefix.Length..];
        }
        else
        {
            path = ScimReferenceUri.NormalizePathEscapes(path);
        }

        var target = ScimServiceBase.InstanceCollection(path, scope.MembershipTypes, scope.ServiceBase);
        if (target is not null
            && FieldForSchema(target.BaseSchema.Id) is not null)
        {
            var id = path[(path.LastIndexOf('/') + 1)..];
            if (id is not ("." or ".."))
            {
                return (target.Name, Uri.UnescapeDataString(id));
            }
        }

        throw Invalid();
    }

    internal static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "The membership must identify one valid resource in the authorized inventory.");

    private static void Assign(
        ref JsonElement field,
        JsonElement value
    )
    {
        if (field.ValueKind != JsonValueKind.Undefined)
        {
            throw Invalid();
        }

        field = value;
    }

    private static string? Text(
        JsonElement field
    ) => field.ValueKind switch
    {
        JsonValueKind.String => field.GetString(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => throw Invalid(),
    };
}
