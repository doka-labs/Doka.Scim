namespace Doka.Scim.Protocol.Resources;

/// <summary>Resolves a replacement against the current authoritative state inside the write transaction.</summary>
[PublicAPI]
public static class ScimReplacement
{
    /// <summary>Applies PUT omission and mutability rules to a validated request.</summary>
    public static ScimResourceInput Apply(
        JsonElement current,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        ScimFilterEvaluator? evaluator = null,
        Func<JsonElement, string?>? resolveGroupMemberId = null,
        ScimPutPolicy? policy = null
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(input);
        evaluator ??= new ScimFilterEvaluator();
        var result = BuildDraft(
            current,
            type,
            input,
            evaluator,
            resolveGroupMemberId,
            policy,
            null);

        ScimResourceInputValidator.ValidateManagerIdentity(result.WritableAttributes, evaluator);

        return result;
    }

    internal static ScimResourceInput BuildDraft(
        JsonElement current,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        ScimFilterEvaluator evaluator,
        Func<JsonElement, string?>? resolveGroupMemberId,
        ScimPutPolicy? policy,
        ICollection<string>? appliedRules,
        Func<string, string, bool>? canWrite = null
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(input);
        var result = input.WritableAttributes.Deserialize<JsonObject>()
            ?? throw new InvalidOperationException("Expected a resource object.");

        var privateInputs = input
            .GetWriteOnlyValues()
            .ToBuilder();

        policy?.Apply(type, current, result, privateInputs, appliedRules);
        Merge(
            type.BaseSchema.Attributes,
            current,
            result,
            evaluator,
            type.BaseSchema.Id,
            resolveGroupMemberId,
            new Kept(canWrite, string.Empty));

        var schemas = result[ScimAttributeNames.Schemas]
                ?.AsArray()
            ?? throw new InvalidOperationException("A bound resource declares its schemas.");

        foreach (var extension in type.Extensions)
        {
            var id = extension.Schema.Id;
            if (!current.TryGetProperty(id, out var previous))
            {
                continue;
            }

            var target = result[id] as JsonObject ?? [];
            Merge(
                extension.Schema.Attributes,
                previous,
                target,
                evaluator,
                id,
                resolveGroupMemberId,
                new Kept(canWrite, string.Empty));

            if (target.Count > 0
                && result[id] is null
                && !IsLeftOut(extension.Schema, target))
            {
                result[id] = target;
                if (schemas.All(entry => entry?.GetValue<string>() != id))
                {
                    schemas.Add(id);
                }
            }
        }

        return new ScimResourceInput(JsonSerializer.SerializeToElement(result), privateInputs.ToImmutable());
    }

    /// <summary>
    ///     Tells whether an omitted extension ends with the request. Values the server assigned belong to the values
    ///     of the client, so they cannot stay alone when the extension requires a value that only the client supplies.
    /// </summary>
    private static bool IsLeftOut(
        ScimSchemaDefinition extension,
        JsonObject kept
    ) => extension.Attributes.All(field => field.Mutability == ScimMutability.ReadOnly || !kept.ContainsKey(field.Name))
        && extension.Attributes.Any(field => field.Required && field.Mutability != ScimMutability.ReadOnly);

    private static void Merge(
        IEnumerable<ScimAttributeDefinition> fields,
        JsonElement current,
        JsonObject result,
        ScimFilterEvaluator evaluator,
        string schema,
        Func<JsonElement, string?>? resolveGroupMemberId,
        Kept kept
    )
    {
        foreach (var field in fields)
        {
            if (!current.TryGetProperty(field.Name, out var old)
                || old.ValueKind == JsonValueKind.Null
                || (field.Mutability == ScimMutability.Immutable && ScimScalarComparison.IsUnassigned(old)))
            {
                continue;
            }

            var provided = result.TryGetPropertyValue(field.Name, out var node);
            if (!provided
                && kept.Keeps(schema, field))
            {
                result[field.Name] = old.Deserialize<JsonNode>();

                continue;
            }

            if (!provided
                && kept.Unwritable(schema, field, old) is { } rest)
            {
                result[field.Name] = rest;

                continue;
            }

            if (field.Mutability is ScimMutability.Immutable or ScimMutability.ReadOnly)
            {
                if (field.Mutability == ScimMutability.Immutable
                    && provided
                    && !Equal(field, old, JsonSerializer.SerializeToElement(node), evaluator, ignoreReadOnly: true))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.Mutability,
                        "An assigned immutable value cannot be changed.");
                }

                result[field.Name] = old.Deserialize<JsonNode>();
            }
            else if (field.Type == ScimAttributeType.Complex)
            {
                MergeComplexField(
                    schema,
                    field,
                    old,
                    node,
                    evaluator,
                    resolveGroupMemberId,
                    kept.CanWrite,
                    kept.Prefix);
            }
        }
    }

    internal static void MergeComplexField(
        string schema,
        ScimAttributeDefinition field,
        JsonElement old,
        JsonNode? replacement,
        ScimFilterEvaluator evaluator,
        Func<JsonElement, string?>? resolveGroupMemberId,
        Func<string, string, bool>? canWrite = null,
        string? prefix = null
    )
    {
        var kept = new Kept(canWrite, prefix + field.Name + ".");
        if (replacement is JsonObject nested
            && old.ValueKind == JsonValueKind.Object)
        {
            Merge(
                field.SubAttributes,
                old,
                nested,
                evaluator,
                schema,
                resolveGroupMemberId,
                kept);
        }
        else if (replacement is JsonArray list
            && old.ValueKind == JsonValueKind.Array)
        {
            MergeEntries(
                schema,
                field,
                old,
                list,
                evaluator,
                resolveGroupMemberId,
                kept);
        }
    }

    private static void MergeEntries(
        string schema,
        ScimAttributeDefinition field,
        JsonElement old,
        JsonArray list,
        ScimFilterEvaluator evaluator,
        Func<JsonElement, string?>? resolveGroupMemberId,
        Kept kept
    )
    {
        if (field.SubAttributes.All(child
            => child.Mutability is not (ScimMutability.Immutable or ScimMutability.ReadOnly)
            && !kept.Keeps(schema, child)))
        {
            return;
        }

        if (schema == ScimIdentitySchemas.Group.Id
            && field.Name == ScimAttributeNames.Members)
        {
            string? Identify(
                JsonElement member
            ) => resolveGroupMemberId?.Invoke(member)
                ?? (member.MemberOrDefault(ScimAttributeNames.Value) is { ValueKind: JsonValueKind.String } id
                    ? id.GetString()
                    : null);

            var prior = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var member in old.EnumerateArray())
            {
                if (Identify(member) is { } id
                    && !prior.TryAdd(id, member))
                {
                    throw ScimJsonInput.Invalid();
                }
            }

            var assigned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in list.OfType<JsonObject>())
            {
                var id = Identify(JsonSerializer.SerializeToElement(member));
                if (id is null)
                {
                    continue;
                }

                if (!assigned.Add(id))
                {
                    throw ScimJsonInput.Invalid();
                }

                if (prior.TryGetValue(id, out var previous))
                {
                    Merge(
                        field.SubAttributes,
                        previous,
                        member,
                        evaluator,
                        schema,
                        resolveGroupMemberId,
                        kept);
                }
            }

            return;
        }

        MergeMatchedEntries(
            schema,
            field,
            old,
            list,
            evaluator,
            resolveGroupMemberId,
            kept);
    }

    internal static int?[] MergeMatchedEntries(
        string schema,
        ScimAttributeDefinition field,
        JsonElement old,
        JsonArray list,
        ScimFilterEvaluator evaluator,
        Func<JsonElement, string?>? resolveGroupMemberId,
        Kept kept = default
    )
    {
        var previousEntries = old
            .EnumerateArray()
            .ToArray();

        var owners = ScimReplacementOwners.Resolve(
            field,
            old,
            JsonSerializer.SerializeToElement(list),
            evaluator,
            inputOmitsReadOnly: true);

        var protectedPrimary = list.Count > 1
            && field.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary)
            && primary is
            {
                Type: ScimAttributeType.Boolean,
                MultiValued: false,
                Mutability: ScimMutability.Immutable or ScimMutability.ReadOnly,
            }
                ? primary.Name
                : null;

        var hasPrimary = false;
        for (var i = 0; i < owners.Length; i++)
        {
            if (list[i] is not JsonObject entry)
            {
                continue;
            }

            if (owners[i] is { } owner)
            {
                Merge(
                    field.SubAttributes,
                    previousEntries[owner],
                    entry,
                    evaluator,
                    schema,
                    resolveGroupMemberId,
                    kept);
            }

            if (protectedPrimary is not null
                && entry[protectedPrimary] is JsonValue value
                && value.GetValue<bool>())
            {
                if (hasPrimary)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.Mutability,
                        "A protected primary value cannot be displaced.");
                }

                hasPrimary = true;
            }
        }

        return owners;
    }

    /// <summary>Compares assigned values according to the registered primitive and complex field semantics.</summary>
    public static bool Equal(
        ScimAttributeDefinition field,
        JsonElement left,
        JsonElement right,
        ScimFilterEvaluator evaluator
    )
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(evaluator);

        return Equal(field, left, right, evaluator, ignoreReadOnly: false);
    }

    internal static bool Equal(
        ScimAttributeDefinition field,
        JsonElement left,
        JsonElement right,
        ScimFilterEvaluator evaluator,
        bool ignoreReadOnly
    )
    {
        if (ScimScalarComparison.IsUnassigned(left)
            || ScimScalarComparison.IsUnassigned(right))
        {
            return ScimScalarComparison.IsUnassigned(left) && ScimScalarComparison.IsUnassigned(right);
        }

        if (left.ValueKind == JsonValueKind.Array
            && right.ValueKind == JsonValueKind.Array)
        {
            return left.GetArrayLength() == right.GetArrayLength()
                && left
                    .EnumerateArray()
                    .Zip(right.EnumerateArray())
                    .All(pair => Equal(field, pair.First, pair.Second, evaluator, ignoreReadOnly));
        }

        if (field.Type == ScimAttributeType.Complex)
        {
            return left.ValueKind == JsonValueKind.Object
                && right.ValueKind == JsonValueKind.Object
                && field.SubAttributes.All(child => (ignoreReadOnly && child.Mutability == ScimMutability.ReadOnly)
                    || Equal(
                        child,
                        left.MemberOrDefault(child.Name),
                        right.MemberOrDefault(child.Name),
                        evaluator,
                        ignoreReadOnly));
        }

        return left.ValueKind != JsonValueKind.Array
            && right.ValueKind != JsonValueKind.Array
            && evaluator.AreEqual(field, left, right);
    }

    /// <summary>Decides which omitted fields a replacement keeps because the caller cannot write them.</summary>
    /// <param name="CanWrite">The write grant of the caller, or null when every omission is a removal.</param>
    /// <param name="Prefix">The path of the parent attribute with a trailing dot, or empty at the top level.</param>
    internal readonly record struct Kept(
        Func<string, string, bool>? CanWrite,
        string? Prefix
    )
    {
        /// <summary>
        ///     Gets whether an omitted field keeps its stored value as a whole: the caller can write neither the field
        ///     nor any of its sub-attributes. A field the caller may write is replaced, so omitting it removes it.
        /// </summary>
        internal bool Keeps(
            string schema,
            ScimAttributeDefinition field
        )
        {
            if (CanWrite is not { } canWrite)
            {
                return false;
            }

            var path = (Prefix ?? string.Empty) + field.Name;

            return !canWrite(schema, path)
                && !field.SubAttributes.Any(child => child.Mutability != ScimMutability.ReadOnly
                    && canWrite(schema, path + "." + child.Name));
        }

        /// <summary>
        ///     Returns the stored sub-attributes of an omitted single-valued complex field that the caller cannot
        ///     write, or null when the omission removes the field: the caller may write all of its writable
        ///     sub-attributes, or the field is multi-valued, whose elements a replacement removes as a whole.
        /// </summary>
        internal JsonObject? Unwritable(
            string schema,
            ScimAttributeDefinition field,
            JsonElement old
        )
        {
            if (CanWrite is not { } canWrite
                || field.MultiValued
                || field.Type != ScimAttributeType.Complex
                || old.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var path = (Prefix ?? string.Empty) + field.Name;
            var rest = new JsonObject();
            foreach (var child in field.SubAttributes)
            {
                if (child.Mutability != ScimMutability.ReadOnly
                    && !canWrite(schema, path + "." + child.Name)
                    && old.TryGetProperty(child.Name, out var value))
                {
                    rest[child.Name] = value.Deserialize<JsonNode>();
                }
            }

            return rest.Count == 0
                ? null
                : rest;
        }
    }
}
