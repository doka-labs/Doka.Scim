namespace Doka.Scim.Protocol.Events;

internal static class ScimPublicationMemberRemoval
{
    internal static List<JsonObject>? Translate(
        ScimPatchOperation operation,
        JsonElement current,
        ScimResourceTypeDefinition type,
        ScimProvisioningScope recipient,
        ScimResourceProjection projection,
        Func<string, bool> allowsPath,
        Func<JsonElement, ImmutableArray<ScimPatchOperation>, JsonElement> replay,
        out JsonElement expected
    )
    {
        expected = current;
        var schema = type.BaseSchema.Id;
        if (schema != ScimIdentitySchemas.Group.Id
            || !Released(ScimAttributeNames.Members))
        {
            return null;
        }

        List<JsonObject> operations = [];
        if (!current.TryGetProperty(ScimAttributeNames.Members, out var members)
            || members.ValueKind == JsonValueKind.Null)
        {
            return operations;
        }

        if (members.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var predicates = MemberPredicates(
            operation,
            members,
            recipient,
            recipient.ServiceBase is not null && Released(ScimAttributePaths.MembersRef),
            Released(ScimAttributePaths.MembersValue));

        if (predicates is null)
        {
            return null;
        }

        if (predicates.Count == 0)
        {
            return operations;
        }

        if (!AppendRemovals(predicates, operations))
        {
            return null;
        }

        var body = new
        {
            schemas = new[] { ScimMessageUris.PatchOp },
            Operations = operations,
        };

        var standard = ScimPatchParser.ParseElement(
            JsonSerializer.SerializeToElement(body),
            type,
            maximumOperations: operations.Count);

        expected = replay(current, [operation]);

        // WHY: A SCIM string selector can match more members than an ordinal Entra identifier.
        // Compare this step before later operations can hide an unintended removal.
        if (!JsonElement.DeepEquals(expected, replay(current, standard)))
        {
            return null;
        }

        return operations;

        bool Released(
            string path
        ) => recipient.CanReadField(schema, path) && projection.IncludesField(schema, path) && allowsPath(path);
    }

    /// <summary>Builds one selector predicate for each member the operation removes.</summary>
    /// <returns>The predicates, or null when a removed member cannot be selected for this recipient.</returns>
    private static List<string>? MemberPredicates(
        ScimPatchOperation operation,
        JsonElement members,
        ScimProvisioningScope recipient,
        bool canUseReference,
        bool canUseValue
    )
    {
        var requested = operation.MemberIds.ToHashSet(StringComparer.Ordinal);
        List<string> predicates = [];
        foreach (var member in members.EnumerateArray())
        {
            var id = ScimMembershipTarget.GetId(recipient, member);
            if (id is null
                || !requested.Contains(id))
            {
                continue;
            }

            if (recipient.RelatedIds is { } allowed
                && !allowed.Contains(id))
            {
                return null;
            }

            if (canUseReference
                && member.TryGetProperty(ScimAttributeNames.Ref, out var reference)
                && reference.ValueKind == JsonValueKind.String)
            {
                predicates.Add("$ref eq " + JsonSerializer.Serialize(reference.GetString()));
            }
            else if (canUseValue
                && member.TryGetProperty(ScimAttributeNames.Value, out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                predicates.Add("value eq " + JsonSerializer.Serialize(value.GetString()));
            }
            else
            {
                return null;
            }
        }

        return predicates;
    }

    /// <summary>Groups the predicates into removals within the default selector limits.</summary>
    /// <returns>False when a single predicate exceeds the selector size limit.</returns>
    private static bool AppendRemovals(
        List<string> predicates,
        List<JsonObject> operations
    )
    {
        var limits = new ScimFilterLimits();
        List<string> group = [];
        var bytes = "members[]"u8.Length;

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < predicates.Count; index++)
        {
            var predicate = predicates[index];
            var length = Encoding.UTF8.GetByteCount(predicate);
            if (group.Count > 0
                && (group.Count == limits.MaximumConditions || length > limits.MaximumUtf8Bytes - bytes - 4))
            {
                AppendRemoval(operations, group);
                bytes = "members[]"u8.Length;
            }

            if (length > limits.MaximumUtf8Bytes - bytes)
            {
                return false;
            }

            if (group.Count > 0)
            {
                bytes += 4;
            }

            bytes += length;
            group.Add(predicate);
        }

        AppendRemoval(operations, group);

        return true;
    }

    private static void AppendRemoval(
        List<JsonObject> operations,
        List<string> group
    )
    {
        operations.Add(
            new JsonObject
            {
                [ScimMessageMembers.Op] = ScimPatchOperations.Remove,
                [ScimMessageMembers.Path] = "members[" + string.Join(" or ", group) + "]",
            });

        group.Clear();
    }
}
