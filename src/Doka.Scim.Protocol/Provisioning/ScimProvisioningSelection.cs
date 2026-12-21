namespace Doka.Scim.Protocol.Provisioning;

internal static class ScimProvisioningSelection
{
    private static readonly ConditionalWeakTable<ImmutableHashSet<string>, string> s_relationshipShapes = new();

    internal static string Variant(
        ScimResourceTypeDefinition type,
        ScimProvisioningAccess access,
        ScimResourceProjection projection,
        string mediaType
    )
    {
        access.VerifyDisclosure(type);
        var related = access.Scope.RelatedIds is { } ids
            ? s_relationshipShapes.GetValue(
                ids,
                values => Convert.ToHexStringLower(
                    SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(values.Order(StringComparer.Ordinal)))))
            : "all";

        string[] fields =
        [
            "resource-json-v2", "identity", mediaType, type.Name, type.Endpoint,
            access.ServiceBase.AbsoluteUri.TrimEnd('/'),
            related, projection.Shape,
        ];

        if (access.DisclosureRevision is { } revision)
        {
            fields = [.. fields, "disclosure-v1", access.Scope.ActorId, revision];
        }

        if (access.Scope.ChannelId is { } channel)
        {
            // WHY: Channels with the same field grants can differ in the type values of a list they see, which the
            // projection shape does not capture.
            fields = [.. fields, "channel-v1", channel];
        }

        if (access.MemberMirror is { } mirror)
        {
            // WHY: The client of a mirroring agreement receives another representation of the same revision. The
            // fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            fields = fields
                .Append("member-mirror-v1")
                .Append(mirror.Usage.Fingerprint)
                .ToArray();
        }

        if (access.PrivateResponseCache is { } cache)
        {
            fields =
            [
                .. fields, access.Scope.ActorId, access.SearchGrant?.PolicyRevision ?? string.Empty, cache.Revision,
            ];
        }

        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(fields)));
    }

    internal static (JsonObject Document, ScimSelectedRepresentation Representation, string Location) Select(
        ScimResourceSnapshot snapshot,
        ScimResourceTypeDefinition type,
        ScimProvisioningAccess access,
        ScimResourceProjection projection,
        string mediaType,
        string? expectedId,
        ScimMemberView view
    )
    {
        var selected = Project(
            snapshot,
            type,
            access,
            projection,
            mediaType,
            expectedId,
            view);

        return (selected.Document,
            ScimSelectedRepresentation.FromCommittedResult(selected.EntityTag, selected.Document, mediaType),
            selected.Location);
    }

    internal static (JsonObject Document, string EntityTag, string Location) Project(
        ScimResourceSnapshot snapshot,
        ScimResourceTypeDefinition type,
        ScimProvisioningAccess access,
        ScimResourceProjection projection,
        string mediaType,
        string? expectedId,
        ScimMemberView view,
        bool redactCompletionCredentials = false
    )
    {
        var (id, metadata) = ReadIdentity(snapshot.Resource, type, projection, expectedId);
        var document = ScimGrantedSnapshot.ReadDocument(snapshot, access.Scope, type);
        var location = Location(access, type, id);
        var meta = metadata is { } source
            ? document[source.Name] as JsonObject
            ?? throw new InvalidOperationException("The stored meta object is missing from the document.")
            : new JsonObject();

        if (metadata is { } supplied)
        {
            if (supplied.Name != ScimAttributeNames.Meta)
            {
                document.Remove(supplied.Name);
            }

            foreach (var member in supplied.Value.EnumerateObject())
            {
                var name = member.Name;
                if (name.Equals(ScimAttributeNames.Version, StringComparison.OrdinalIgnoreCase)
                    || name.Equals(ScimAttributeNames.Location, StringComparison.OrdinalIgnoreCase)
                    || name.Equals(ScimAttributeNames.ResourceType, StringComparison.OrdinalIgnoreCase))
                {
                    meta.Remove(name);
                }
            }
        }

        document[ScimAttributeNames.Meta] = meta;
        meta[ScimAttributeNames.ResourceType] = type.Name;
        meta[ScimAttributeNames.Location] = location;
        meta[ScimAttributeNames.Version] = string.Empty;
        var selected = projection.Apply(JsonSerializer.SerializeToElement(document));
        if (access.MemberMirror is { } mirror
            && !view.Unmirrored)
        {
            // WHY: The view is a parameter of every response path, so a path that never read the carriers fails
            // loudly instead of showing a mirroring client the targets it would send again.
            var recorded = view.Carriers
                ?? throw new InvalidOperationException("A response to a mirroring client needs its carriers.");

            ScimMemberRewrite.Mirror(mirror, selected, (rule, element) => recorded.IsCarrier(id, rule.Key, element));
        }

        if (selected[ScimAttributeNames.Schemas] is JsonArray { Count: > 1 } schemas)
        {
            var ordered = schemas
                .Skip(1)
                .Select(value => (value ?? throw new InvalidOperationException("A schema URI is null."))
                    .GetValue<string>())
                .Order(StringComparer.Ordinal)
                .ToArray();

            schemas.Clear();
            schemas.Add(type.BaseSchema.Id);
            foreach (var idValue in ordered)
            {
                schemas.Add(idValue);
            }
        }

        SortObjectKeys(selected);
        var selectedMeta = selected[ScimAttributeNames.Meta] as JsonObject;
        var versionedMeta = selectedMeta?.ContainsKey(ScimAttributeNames.Version) == true
            ? selectedMeta
            : null;

        var token = ScimResourceVersion.Token(access.Scope, type.Name, id, snapshot.Revision);
        var variant = ScimResourceVersion.WithManagerDisplay(Variant(type, access, projection, mediaType), selected);
        if (redactCompletionCredentials && access.DisclosureRevision is not null)
        {
            variant = Convert.ToHexStringLower(
                SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { "redacted-completion-v1", variant })));
        }

        var tag = ScimResourceVersion.Tag(variant, token);
        if (versionedMeta is not null)
        {
            versionedMeta[ScimAttributeNames.Version] = tag;
        }

        return (selected, tag, location);
    }

    private static (string Id, JsonProperty? Metadata) ReadIdentity(
        JsonElement resource,
        ScimResourceTypeDefinition type,
        ScimResourceProjection projection,
        string? expectedId
    )
    {
        JsonProperty? identity = null, schemas = null, metadata = null;
        if (resource.ValueKind == JsonValueKind.Object)
        {
            foreach (var member in resource.EnumerateObject())
            {
                var name = member.Name;
                if (name.Equals(ScimAttributeNames.Id, StringComparison.OrdinalIgnoreCase))
                {
                    Bind(ref identity, member);
                }
                else if (name.Equals(ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase))
                {
                    Bind(ref schemas, member);
                }
                else if (name.Equals(ScimAttributeNames.Meta, StringComparison.OrdinalIgnoreCase))
                {
                    Bind(ref metadata, member);
                }
            }
        }

        var boundSchemas = new Dictionary<string, ScimSchemaDefinition>(StringComparer.Ordinal);
        if (schemas is not { } declared
            || !ScimResourceInputValidator.TryBindDeclaredSchemas(
                declared.Value,
                type,
                boundSchemas,
                projection.AllowsSchema)
            || !projection.HasValidExtensionContainers(resource, boundSchemas)
            || metadata is { Value.ValueKind: not JsonValueKind.Object })
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The stored representation does not match the requested resource type.");
        }

        var id = identity is { Value.ValueKind: JsonValueKind.String } key
            ? key.Value.GetString()
            : null;

        if (!ScimResourceIdAllocator.IsAddressable(id)
            || (expectedId is not null && id != expectedId))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The stored representation does not match the requested resource identity.");
        }

        if (metadata is { } supplied)
        {
            JsonProperty? resourceType = null;
            foreach (var member in supplied.Value.EnumerateObject())
            {
                if (member.Name.Equals(ScimAttributeNames.ResourceType, StringComparison.OrdinalIgnoreCase))
                {
                    Bind(ref resourceType, member);
                }
            }

            if (resourceType is { } descriptor
                && (descriptor.Value.ValueKind != JsonValueKind.String || descriptor.Value.GetString() != type.Name))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The stored representation does not match the requested resource type.");
            }
        }

        return (id, metadata);

        static void Bind(
            ref JsonProperty? found,
            JsonProperty property
        )
        {
            if (found.HasValue)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The stored representation has ambiguous resource metadata.");
            }

            found = property;
        }
    }

    private static void SortObjectKeys(
        JsonObject resource
    )
    {
        // WHY: A relational reload can enumerate the same attributes in a different order than the write body.
        Stack<JsonNode> pending = [];
        pending.Push(resource);
        while (pending.TryPop(out var node))
        {
            if (node is JsonObject fields)
            {
                string? previous = null;
                var requiresSort = false;
                foreach (var member in fields)
                {
                    requiresSort |= string.CompareOrdinal(previous, member.Key) > 0;
                    previous = member.Key;
                    if (member.Value is JsonObject or JsonArray)
                    {
                        pending.Push(member.Value);
                    }
                }

                if (requiresSort)
                {
                    var ordered = fields.ToArray();
                    Array.Sort(ordered, static (left, right) => string.CompareOrdinal(left.Key, right.Key));
                    fields.Clear();
                    foreach (var member in ordered)
                    {
                        fields.Add(member.Key, member.Value);
                    }
                }
            }
            else if (node is JsonArray elements)
            {
                // WHY: The indexable collection is walked by index; the body leaves it unchanged.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var i = 0; i < elements.Count; i++)
                {
                    var member = elements[i];
                    if (member is JsonObject or JsonArray)
                    {
                        pending.Push(member);
                    }
                }
            }
        }
    }

    internal static string Location(
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string id
    ) => ScimServiceBase.ResourceLocation(access.ServiceBase.AbsoluteUri, type, id);
}
