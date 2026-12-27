namespace Doka.Scim.Protocol.Patch;

/// <summary>Applies an authorized PATCH to an isolated copy of the current SCIM resource.</summary>
[PublicAPI]
public static partial class ScimPatchApplicator
{
    /// <summary>
    ///     Applies every operation in order. A failure discards the entire draft, including credential work.
    /// </summary>
    /// <remarks>
    ///     The writer supplies canonical current state, checks permissions and the revision, and owns the final
    ///     transaction.
    /// </remarks>
    public static ScimPatchResult Apply(
        JsonElement current,
        ScimResourceTypeDefinition resource,
        ImmutableArray<ScimPatchOperation> operations,
        ScimFilterEvaluator evaluator,
        Func<string, bool>? hasStoredWriteOnlyValue = null,
        Func<JsonElement, string?>? resolveGroupMemberId = null,
        Func<string, string, bool>? canWritePrivateField = null
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(evaluator);

        return ApplyWithProtectedPrimary(
            current,
            resource,
            operations,
            evaluator,
            null,
            hasStoredWriteOnlyValue,
            resolveGroupMemberId,
            canWritePrivateField);
    }

    /// <summary>
    ///     Applies an authorized PATCH using the host's protected primary values for the same resource version.
    /// </summary>
    /// <remarks>The lookup receives canonical JSON pointers into the original resource. Return false for a known
    /// absent or false flag, true for a selected owner, and null when its state is unavailable. The result carries
    /// protected writes separately from the visible resource.</remarks>
    public static ScimPatchResult ApplyWithProtectedPrimary(
        JsonElement current,
        ScimResourceTypeDefinition resource,
        ImmutableArray<ScimPatchOperation> operations,
        ScimFilterEvaluator evaluator,
        Func<string, bool?>? storedPrimary,
        Func<string, bool>? hasStoredWriteOnlyValue = null,
        Func<JsonElement, string?>? resolveGroupMemberId = null,
        Func<string, string, bool>? canWritePrivateField = null
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(evaluator);
        var patch = ApplyDraft(
            current,
            resource,
            operations,
            evaluator,
            hasStoredWriteOnlyValue,
            resolveGroupMemberId,
            canWritePrivateField,
            storedPrimary);

        ScimResourceInputValidator.ValidateManagerIdentity(patch.Resource, evaluator);

        return patch;
    }

    /// <summary>
    ///     Applies an authorized PATCH with access to protected values and separately authorized selector fields.
    /// </summary>
    /// <remarks>The writer binds the lookup to the same tenant, source, resource and revision. It receives
    /// canonical JSON pointers into the original resource. Return the requested JSON value, null for a known
    /// absent value, or a JsonElement of kind Undefined when unavailable. Commit the protected assignments
    /// together with the visible draft. Merged values may contain retained private siblings. Bind the selector
    /// grant to the operation, source, resource and fields before comparing any protected value.</remarks>
    public static ScimPatchResult ApplyWithProtectedValues(
        JsonElement current,
        ScimResourceTypeDefinition resource,
        ImmutableArray<ScimPatchOperation> operations,
        ScimFilterEvaluator evaluator,
        Func<string, JsonElement?> storedProtectedValue,
        Func<string, bool>? hasStoredWriteOnlyValue = null,
        Func<JsonElement, string?>? resolveGroupMemberId = null,
        Func<string, string, bool>? canWritePrivateField = null,
        Func<string, string, bool>? canReadSelectorField = null
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(evaluator);
        ArgumentNullException.ThrowIfNull(storedProtectedValue);

        bool? Primary(
            string pointer
        ) => storedProtectedValue(pointer) switch
        {
            { ValueKind: JsonValueKind.True } => true,
            { ValueKind: JsonValueKind.False } => false,
            null when hasStoredWriteOnlyValue?.Invoke(pointer) != true => false,
            _ => null,
        };

        var patch = ApplyDraft(
            current,
            resource,
            operations,
            evaluator,
            hasStoredWriteOnlyValue,
            resolveGroupMemberId,
            canWritePrivateField,
            Primary,
            storedProtectedValue,
            canReadSelectorField);

        ScimResourceInputValidator.ValidateManagerIdentity(patch.Resource, evaluator);

        return patch;
    }

    internal static ScimPatchResult ApplyDraft(
        JsonElement current,
        ScimResourceTypeDefinition resource,
        ImmutableArray<ScimPatchOperation> operations,
        ScimFilterEvaluator evaluator,
        Func<string, bool>? hasStoredWriteOnlyValue,
        Func<JsonElement, string?>? resolveGroupMemberId,
        Func<string, string, bool>? canWritePrivateField,
        Func<string, bool?>? storedPrimary = null,
        Func<string, JsonElement?>? storedPrivateObject = null,
        Func<string, string, bool>? canReadSelectorField = null
    )
    {
        if (operations.IsDefaultOrEmpty)
        {
            throw new ArgumentException("Expected a nonempty operation sequence.", nameof(operations));
        }

        var draft = Begin(
            current,
            resource,
            operations,
            evaluator,
            hasStoredWriteOnlyValue,
            resolveGroupMemberId,
            canWritePrivateField,
            storedPrimary,
            storedPrivateObject,
            canReadSelectorField);

        JsonElement result = default;
        foreach (var operation in operations)
        {
            result = draft.ApplyOperation(operation);
        }

        return draft.Finish(current, result);
    }

    internal static JsonElement? AppendPrivateElements(
        ScimPrivateFieldPath field,
        JsonElement previous,
        JsonElement added,
        ScimFilterEvaluator evaluator
    )
    {
        if (field.Field.Type != ScimAttributeType.Complex
            && added.GetArrayLength() == 1)
        {
            if (previous.ValueKind != JsonValueKind.Array)
            {
                return added;
            }

            var item = added[0];
            var key = evaluator.ListComponentKey(field.Field, item);
            foreach (var existing in previous.EnumerateArray())
            {
                if (Equals(evaluator.ListComponentKey(field.Field, existing), key))
                {
                    return null;
                }
            }

            return JsonSerializer.SerializeToElement(
                previous
                    .EnumerateArray()
                    .Append(item));
        }

        var entries = previous.ValueKind == JsonValueKind.Array
            ? previous
                .EnumerateArray()
                .ToList()
            : [];

        var originalCount = entries.Count;
        if (field.Field.Type != ScimAttributeType.Complex)
        {
            var keys = entries
                .Select(item => evaluator.ListComponentKey(field.Field, item))
                .ToHashSet();

            foreach (var item in added.EnumerateArray())
            {
                if (keys.Add(evaluator.ListComponentKey(field.Field, item)))
                {
                    entries.Add(item);
                }
            }

            return entries.Count == originalCount
                ? null
                : JsonSerializer.SerializeToElement(entries);
        }

        var primaryIndex = -1;
        foreach (var item in added.EnumerateArray())
        {
            if (entries.Exists(existing => ScimReplacement.Equal(
                field.Field,
                existing,
                item,
                evaluator,
                ignoreReadOnly: true)))
            {
                continue;
            }

            if (field.Field.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary)
                && primary.Type == ScimAttributeType.Boolean
                && item.TryGetProperty(primary.Name, out var selected)
                && selected.ValueKind == JsonValueKind.True)
            {
                primaryIndex = entries.Count;
            }

            entries.Add(item);
        }

        if (entries.Count == originalCount)
        {
            return null;
        }

        var result = JsonSerializer.SerializeToElement(entries);
        if (primaryIndex >= 0)
        {
            var list = JsonArray.Create(result)
                ?? throw new InvalidOperationException("The serialized list is an array.");

            var primary = list[primaryIndex] as JsonObject
                ?? throw new InvalidOperationException("A complex list element is an object.");

            Draft.SetPrimary(field.Field, list, [primary]);
            result = JsonSerializer.SerializeToElement(list);
        }

        ScimMultiValueIdentity.Validate(field.Schema.Id, field.Field, result, evaluator);

        return result;
    }

    internal static Draft Begin(
        JsonElement current,
        ScimResourceTypeDefinition resource,
        ImmutableArray<ScimPatchOperation> operations,
        ScimFilterEvaluator evaluator,
        Func<string, bool>? hasStoredWriteOnlyValue,
        Func<JsonElement, string?>? resolveGroupMemberId,
        Func<string, string, bool>? canWritePrivateField,
        Func<string, bool?>? storedPrimary = null,
        Func<string, JsonElement?>? storedPrivateObject = null,
        Func<string, string, bool>? canReadSelectorField = null
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentNullException.ThrowIfNull(evaluator);
        if (current.ValueKind != JsonValueKind.Object
            || operations.IsDefault)
        {
            throw new ArgumentException("Expected a current SCIM resource and an operation sequence.");
        }

        var draft = new Draft(
            resource,
            evaluator,
            hasStoredWriteOnlyValue,
            resolveGroupMemberId,
            canWritePrivateField,
            storedPrimary,
            storedPrivateObject,
            canReadSelectorField);

        draft.Initialize(current, operations);

        return draft;
    }
}
