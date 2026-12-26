namespace Doka.Scim.Protocol.Discovery;

/// <summary>Produces a SCIM Schema resource for the authorized schema and attribute view.</summary>
[PublicAPI]
public static class ScimSchemaDocument
{
    /// <summary>
    ///     Builds a schema resource using its absolute discovery location and the visible attribute paths.
    /// </summary>
    public static JsonObject Create(
        ScimSchemaDefinition schema,
        Uri location,
        Func<string, bool> isAttributeVisible
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(isAttributeVisible);

        return Build(schema, location, isAttributeVisible, static _ => true);
    }

    internal static JsonObject? CreateAuthorized(
        ScimSchemaDefinition schema,
        Uri location,
        Func<string, bool> isAttributeVisible,
        Func<string, bool> canReadMetadata
    )
    {
        if (!canReadMetadata(ScimAttributeNames.Schemas)
            || !canReadMetadata(ScimAttributeNames.Id)
            || !canReadMetadata(ScimAttributeNames.Attributes))
        {
            return null;
        }

        var document = Build(schema, location, isAttributeVisible, canReadMetadata);

        return schema.Attributes.IsEmpty || document[ScimAttributeNames.Attributes] is JsonArray { Count: > 0 }
            ? document
            : null;
    }

    /// <summary>
    ///     Removes the resource types the caller has no access to from the reference and member type descriptors.
    /// </summary>
    /// <remarks>
    ///     A descriptor without a remaining target leaves out the characteristic, which RFC 7643 section 8.7.2 makes
    ///     optional. Without resource types the document keeps the targets its definition declares.
    /// </remarks>
    internal static void NameServedTypes(
        JsonObject document,
        ScimSchemaDefinition schema,
        ImmutableArray<ScimResourceTypeDefinition> served
    )
    {
        if (served.IsEmpty)
        {
            return;
        }

        var names = served
            .Select(resourceType => resourceType.Name)
            .ToHashSet(StringComparer.Ordinal);

        KeepServedReferences(document[ScimAttributeNames.Attributes], names);
        if (schema.Id != ScimIdentitySchemas.Group.Id)
        {
            return;
        }

        // WHY: A write accepts only a members.type that names a declared target of members.$ref.
        var members = Descriptor(document[ScimAttributeNames.Attributes], ScimAttributeNames.Members);
        if (Descriptor(members?[ScimAttributeNames.SubAttributes], ScimAttributeNames.Type) is { } type
            && type.ContainsKey(ScimAttributeNames.CanonicalValues))
        {
            var targets = schema
                .Attributes
                .Where(attribute => attribute.Name == ScimAttributeNames.Members)
                .SelectMany(attribute => attribute.SubAttributes)
                .Where(child => child.Name == ScimAttributeNames.Ref)
                .SelectMany(child => child.ReferenceTypes)
                .Where(names.Contains)
                .ToArray();

            Assign(type, ScimAttributeNames.CanonicalValues, targets);
        }
    }

    private static void KeepServedReferences(
        JsonNode? descriptors,
        HashSet<string> served
    )
    {
        if (descriptors is not JsonArray items)
        {
            return;
        }

        foreach (var descriptor in items.OfType<JsonObject>())
        {
            if (descriptor[ScimAttributeNames.ReferenceTypes] is JsonArray declared)
            {
                var targets = declared
                    .Select(target => target?.GetValue<string>())
                    .OfType<string>()
                    .Where(target => target is ScimReferenceTypes.External or ScimReferenceTypes.Uri
                        || served.Contains(target))
                    .ToArray();

                Assign(descriptor, ScimAttributeNames.ReferenceTypes, targets);
            }

            KeepServedReferences(descriptor[ScimAttributeNames.SubAttributes], served);
        }
    }

    private static void Assign(
        JsonObject descriptor,
        string characteristic,
        string[] values
    )
    {
        if (values.Length == 0)
        {
            descriptor.Remove(characteristic);
        }
        else
        {
            descriptor[characteristic] = Strings(values);
        }
    }

    private static JsonObject? Descriptor(
        JsonNode? descriptors,
        string attribute
    ) => (descriptors as JsonArray)
        ?.OfType<JsonObject>()
        .FirstOrDefault(item => item[ScimAttributeNames.Name]
                ?.GetValue<string>()
            == attribute);

    private static JsonObject Build(
        ScimSchemaDefinition schema,
        Uri location,
        Func<string, bool> isAttributeVisible,
        Func<string, bool> canReadMetadata
    )
    {
        JsonArray attributes = [];
        foreach (var attribute in CommonAttributes(schema))
        {
            if (Describe(
                    attribute,
                    attribute.Name,
                    path => attribute.Name != ScimAttributeNames.ExternalId || isAttributeVisible(path),
                    ScimAttributeNames.Attributes,
                    canReadMetadata) is { } descriptor)
            {
                attributes.Add(descriptor);
            }
        }

        foreach (var attribute in schema.Attributes)
        {
            if (Describe(
                    attribute,
                    attribute.Name,
                    isAttributeVisible,
                    ScimAttributeNames.Attributes,
                    canReadMetadata) is { } descriptor)
            {
                attributes.Add(descriptor);
            }
        }

        JsonObject document = new()
        {
            [ScimAttributeNames.Schemas] = new JsonArray(ScimSchemaUris.Schema),
            [ScimAttributeNames.Id] = schema.Id,
            [ScimAttributeNames.Attributes] = attributes,
        };

        if (canReadMetadata(ScimAttributeNames.Meta))
        {
            JsonObject meta = [];
            if (canReadMetadata(ScimAttributePaths.MetaResourceType))
            {
                meta[ScimAttributeNames.ResourceType] = "Schema";
            }

            if (canReadMetadata(ScimAttributePaths.MetaLocation))
            {
                meta[ScimAttributeNames.Location] = location.AbsoluteUri;
            }

            if (meta.Count != 0)
            {
                document[ScimAttributeNames.Meta] = meta;
            }
        }

        if (schema.Name is not null
            && canReadMetadata(ScimAttributeNames.Name))
        {
            document[ScimAttributeNames.Name] = schema.Name;
        }

        if (schema.Description is not null
            && canReadMetadata(ScimAttributeNames.Description))
        {
            document[ScimAttributeNames.Description] = schema.Description;
        }

        return document;
    }

    // WHY: RFC 7643 section 3.1 lets existing schema definitions list the common attributes, with the
    // characteristics of section 3.1 taking precedence. The core User and Group schemas list them so a client sees
    // id, externalId and meta with those characteristics; id and meta are assigned by the provider and visible to
    // every caller who may read the resource.
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-3.1
    private static IEnumerable<ScimAttributeDefinition> CommonAttributes(
        ScimSchemaDefinition schema
    ) => schema.Id == ScimIdentitySchemas.User.Id || schema.Id == ScimIdentitySchemas.Group.Id
        ? ScimCoreAttributes.Common.Values.Where(attribute => attribute.Name != ScimAttributeNames.Schemas)
        : [];

    private static JsonObject? Describe(
        ScimAttributeDefinition attribute,
        string path,
        Func<string, bool> isVisible,
        string descriptorPath,
        Func<string, bool> canReadMetadata
    )
    {
        bool Read(
            string member
        ) => canReadMetadata(string.Concat(descriptorPath, ".", member));

        if (!isVisible(path)
            || !Read(ScimAttributeNames.Name)
            || !Read(ScimAttributeNames.Type)
            || !Read(ScimAttributeNames.MultiValued)
            || !Read(ScimAttributeNames.Required)
            || !Read(ScimAttributeNames.Mutability)
            || !Read(ScimAttributeNames.Returned)
            || (attribute.Description is not null && !Read(ScimAttributeNames.Description)))
        {
            return null;
        }

        var caseSensitiveType =
            attribute.Type is ScimAttributeType.Text or ScimAttributeType.Binary or ScimAttributeType.Reference;

        // WHY: RFC 7643 section 2.3 gives boolean, dateTime, binary and complex values no uniqueness at all.
        var uniquenessApplies = attribute.Type is ScimAttributeType.Text
            or ScimAttributeType.Reference
            or ScimAttributeType.FractionalNumber
            or ScimAttributeType.WholeNumber;

        var showCaseExact = attribute.CaseExact.HasValue && Read(ScimAttributeNames.CaseExact);
        var showUniqueness = uniquenessApplies && Read(ScimAttributeNames.Uniqueness);
        if ((caseSensitiveType && !showCaseExact)
            || (uniquenessApplies && !showUniqueness)
            || (attribute.Type == ScimAttributeType.Reference && !Read(ScimAttributeNames.ReferenceTypes)))
        {
            return null;
        }

        JsonObject result = new()
        {
            [ScimAttributeNames.Name] = attribute.Name,
            [ScimAttributeNames.Type] = attribute.Type.GetWireName(),
            [ScimAttributeNames.MultiValued] = attribute.MultiValued,
            [ScimAttributeNames.Required] = attribute.Required,
            [ScimAttributeNames.Mutability] = JsonNamingPolicy.CamelCase.ConvertName(attribute.Mutability.ToString()),
            [ScimAttributeNames.Returned] = JsonNamingPolicy.CamelCase.ConvertName(attribute.Returned.ToString()),
        };

        if (showUniqueness)
        {
            result[ScimAttributeNames.Uniqueness] =
                JsonNamingPolicy.CamelCase.ConvertName(attribute.Uniqueness.ToString());
        }

        if (showCaseExact && attribute.CaseExact is { } caseExact)
        {
            result[ScimAttributeNames.CaseExact] = caseExact;
        }

        if (attribute.Description is not null)
        {
            result[ScimAttributeNames.Description] = attribute.Description;
        }

        if (!attribute.CanonicalValues.IsEmpty
            && Read(ScimAttributeNames.CanonicalValues))
        {
            result[ScimAttributeNames.CanonicalValues] = Strings(attribute.CanonicalValues);
        }

        if (!attribute.ReferenceTypes.IsEmpty)
        {
            result[ScimAttributeNames.ReferenceTypes] = Strings(attribute.ReferenceTypes);
        }

        return attribute.SubAttributes.IsEmpty
            ? result
            : WithChildren(result, attribute, path, isVisible, descriptorPath, canReadMetadata);
    }

    /// <summary>Adds the visible sub-attribute descriptors to a complex attribute descriptor.</summary>
    /// <returns>The descriptor, or null when none of its sub-attributes is visible.</returns>
    private static JsonObject? WithChildren(
        JsonObject result,
        ScimAttributeDefinition attribute,
        string path,
        Func<string, bool> isVisible,
        string descriptorPath,
        Func<string, bool> canReadMetadata
    )
    {
        var childPath = string.Concat(descriptorPath, ".subAttributes");
        if (!canReadMetadata(childPath))
        {
            return attribute.SubAttributes.Any(child => isVisible(string.Concat(path, ".", child.Name)))
                ? result
                : null;
        }

        JsonArray children = [];
        foreach (var child in attribute.SubAttributes)
        {
            if (Describe(child, string.Concat(path, ".", child.Name), isVisible, childPath, canReadMetadata) is
                { } visible)
            {
                children.Add(visible);
            }
        }

        if (children.Count == 0)
        {
            return null;
        }

        result[ScimAttributeNames.SubAttributes] = children;

        return result;
    }

    private static JsonArray Strings(
        IEnumerable<string> values
    ) => [.. values];
}
