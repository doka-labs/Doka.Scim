namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Checks effective mutations against host field grants while the prior revision is protected.</summary>
[PublicAPI]
public static class ScimFieldWriteAuthorization
{
    /// <summary>Validates actual changed fields, including fields implicitly removed by replacement.</summary>
    public static void ValidateChanges(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonElement before,
        JsonElement after
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);

        ValidateChanges(scope, type, before, after, null, null);
    }

    internal static void ValidateChanges(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonElement before,
        JsonElement after,
        ScimPatchResult? patch,
        ScimFilterEvaluator? evaluator
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        evaluator ??= new ScimFilterEvaluator(null, scope.ServiceBase, scope.MembershipTypes);
        ScimChannelElements.Authorize(scope, type, before, after, evaluator);
        ValidateFieldChanges(scope, type, before, after, patch, evaluator);
    }

    /// <summary>
    ///     Validates the changed fields against the field grants only; the caller authorizes the elements per type
    ///     value with <see cref="ScimChannelElements.Authorize" />.
    /// </summary>
    internal static void ValidateFieldChanges(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonElement before,
        JsonElement after,
        ScimPatchResult? patch,
        ScimFilterEvaluator? evaluator
    )
    {
        CheckObject(
            scope,
            type.BaseSchema,
            before,
            after,
            type,
            patch,
            evaluator);

        foreach (var extension in type.Extensions)
        {
            CheckObject(
                scope,
                extension.Schema,
                before.MemberOrDefault(extension.Schema.Id),
                after.MemberOrDefault(extension.Schema.Id),
                null,
                patch,
                evaluator);
        }
    }

    private static void CheckObject(
        ScimProvisioningScope scope,
        ScimSchemaDefinition schema,
        JsonElement before,
        JsonElement after,
        ScimResourceTypeDefinition? baseType,
        ScimPatchResult? patch,
        ScimFilterEvaluator? evaluator
    )
    {
        var prefix = baseType is null
            ? "/" + ScimJsonPointer.Escape(schema.Id)
            : string.Empty;

        foreach (var field in schema.Attributes)
        {
            CheckField(
                scope,
                schema.Id,
                field,
                before.MemberOrDefault(field.Name),
                after.MemberOrDefault(field.Name),
                prefix,
                patch,
                evaluator);
        }

        foreach (var method in ScimDeviceSchemas.BlePairingMethods)
        {
            if (ScimDeviceSchemas.TryGetBlePairingMethod(schema, method.Id, out _))
            {
                foreach (var attribute in method.Attributes)
                {
                    CheckField(
                        scope,
                        method.Id,
                        attribute,
                        before
                            .MemberOrDefault(method.Id)
                            .MemberOrDefault(attribute.Name),
                        after
                            .MemberOrDefault(method.Id)
                            .MemberOrDefault(attribute.Name),
                        prefix + "/" + ScimJsonPointer.Escape(method.Id),
                        patch,
                        evaluator);
                }
            }
        }

        if (baseType is not null
            && baseType.TryResolveAttribute(null, ScimAttributeNames.ExternalId, null, out var external))
        {
            CheckField(
                scope,
                schema.Id,
                external,
                before.MemberOrDefault(external.Name),
                after.MemberOrDefault(external.Name),
                prefix,
                patch,
                evaluator);
        }
    }

    /// <summary>
    ///     Keeps the stored value of every field the caller cannot write whose new value equals it by the attribute
    ///     characteristics, such as a userName that differs only in case.
    /// </summary>
    /// <remarks>
    ///     WHY: An equal value of a field the caller may only read is accepted, but it must not change the stored
    ///     spelling; the caller has no right to write that field.
    /// </remarks>
    internal static void KeepEqualValues(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        ScimFilterEvaluator? evaluator,
        ScimRestoredFields restored
    )
    {
        evaluator ??= new ScimFilterEvaluator(null, scope.ServiceBase, scope.MembershipTypes);
        KeepEqualValues(
            scope,
            type.BaseSchema.Id,
            type.BaseSchema.Attributes,
            previous,
            desired,
            evaluator,
            restored);

        if (type.TryResolveAttribute(null, ScimAttributeNames.ExternalId, null, out var external))
        {
            KeepEqualValues(
                scope,
                type.BaseSchema.Id,
                [external],
                previous,
                desired,
                evaluator,
                restored);
        }

        foreach (var extension in type.Extensions)
        {
            if (previous[extension.Schema.Id] is JsonObject before
                && desired[extension.Schema.Id] is JsonObject after)
            {
                KeepEqualValues(
                    scope,
                    extension.Schema.Id,
                    extension.Schema.Attributes,
                    before,
                    after,
                    evaluator,
                    restored);

                foreach (var method in ScimDeviceSchemas.BlePairingMethods)
                {
                    if (ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, method.Id, out _)
                        && before[method.Id] is JsonObject storedMethod
                        && after[method.Id] is JsonObject currentMethod)
                    {
                        KeepEqualValues(
                            scope,
                            method.Id,
                            method.Attributes,
                            storedMethod,
                            currentMethod,
                            evaluator,
                            restored);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Keeps the stored value of every sub-attribute the caller cannot write in the elements of a list it can
    ///     write, for each element that <see cref="ValidateFieldChanges" /> matches with a stored one.
    /// </summary>
    internal static void KeepEqualElements(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired,
        ScimPatchResult? patch,
        ScimFilterEvaluator evaluator,
        ScimRestoredFields restored
    )
    {
        KeepEqualElements(
            scope,
            type.BaseSchema,
            string.Empty,
            previous,
            desired,
            patch,
            evaluator,
            restored);

        foreach (var extension in type.Extensions)
        {
            if (previous[extension.Schema.Id] is JsonObject before
                && desired[extension.Schema.Id] is JsonObject after)
            {
                KeepEqualElements(
                    scope,
                    extension.Schema,
                    "/" + ScimJsonPointer.Escape(extension.Schema.Id),
                    before,
                    after,
                    patch,
                    evaluator,
                    restored);
            }
        }
    }

    private static void KeepEqualElements(
        ScimProvisioningScope scope,
        ScimSchemaDefinition schema,
        string prefix,
        JsonObject previous,
        JsonObject desired,
        ScimPatchResult? patch,
        ScimFilterEvaluator evaluator,
        ScimRestoredFields restored
    )
    {
        foreach (var field in schema.Attributes)
        {
            if (field is not { MultiValued: true, Type: ScimAttributeType.Complex }
                || previous[field.Name] is not JsonArray stored
                || desired[field.Name] is not JsonArray current)
            {
                continue;
            }

            var guarded = field
                .SubAttributes
                .Where(child => child.Mutability != ScimMutability.ReadOnly
                    && !scope.CanWriteField(schema.Id, field.Name + "." + child.Name))
                .ToList();

            if (guarded.Count == 0)
            {
                continue;
            }

            var before = JsonSerializer.SerializeToElement(stored);
            var after = JsonSerializer.SerializeToElement(current);
            var matches = MatchElements(
                field,
                before,
                after,
                evaluator,
                patch,
                prefix + "/" + field.Name,
                null);

            for (var index = 0; index < matches.Length; index++)
            {
                if (matches[index] is { } original
                    && stored[original] is JsonObject storedElement
                    && current[index] is JsonObject currentElement)
                {
                    KeepEqualChildren(
                        schema.Id,
                        field,
                        guarded,
                        storedElement,
                        currentElement,
                        evaluator,
                        restored);
                }
            }
        }
    }

    private static void KeepEqualChildren(
        string schemaId,
        ScimAttributeDefinition attribute,
        IEnumerable<ScimAttributeDefinition> guarded,
        JsonObject stored,
        JsonObject current,
        ScimFilterEvaluator evaluator,
        ScimRestoredFields restored
    )
    {
        foreach (var child in guarded)
        {
            if (stored[child.Name] is { } storedChild
                && current[child.Name] is { } currentChild
                && ScimValueEquality.Equal(
                    child,
                    JsonSerializer.SerializeToElement(storedChild),
                    JsonSerializer.SerializeToElement(currentChild),
                    evaluator))
            {
                restored.AddChild(schemaId, attribute, child, storedChild, currentChild);
                current[child.Name] = storedChild.DeepClone();
            }
        }
    }

    private static void KeepEqualValues(
        ScimProvisioningScope scope,
        string schema,
        IEnumerable<ScimAttributeDefinition> fields,
        JsonObject previous,
        JsonObject desired,
        ScimFilterEvaluator evaluator,
        ScimRestoredFields restored
    )
    {
        foreach (var field in fields)
        {
            if (field.Mutability == ScimMutability.ReadOnly
                || previous[field.Name] is not { } stored
                || desired[field.Name] is not { } current)
            {
                continue;
            }

            if (!scope.CanWriteField(schema, field.Name))
            {
                if (ScimValueEquality.Equal(
                    field,
                    JsonSerializer.SerializeToElement(stored),
                    JsonSerializer.SerializeToElement(current),
                    evaluator))
                {
                    restored.Add(schema, field, stored, current);
                    desired[field.Name] = stored.DeepClone();
                }

                continue;
            }

            if (field is { MultiValued: false, Type: ScimAttributeType.Complex }
                && stored is JsonObject storedObject
                && current is JsonObject currentObject)
            {
                KeepEqualChildren(
                    schema,
                    field,
                    field.SubAttributes.Where(child => child.Mutability != ScimMutability.ReadOnly
                        && !scope.CanWriteField(schema, field.Name + "." + child.Name)),
                    storedObject,
                    currentObject,
                    evaluator,
                    restored);
            }
        }
    }

    internal static void CheckField(
        ScimProvisioningScope scope,
        string schemaId,
        ScimAttributeDefinition field,
        JsonElement before,
        JsonElement after,
        string prefix,
        ScimPatchResult? patch,
        ScimFilterEvaluator? evaluator
    )
    {
        if (field.Mutability == ScimMutability.ReadOnly)
        {
            return;
        }

        evaluator ??= new ScimFilterEvaluator(null, scope.ServiceBase, scope.MembershipTypes);

        // WHY: A field the caller may only read accepts the value it already has, so equality follows the attribute
        // characteristics such as caseExact instead of the exact JSON text.
        if (ScimValueEquality.Equal(field, before, after, evaluator))
        {
            return;
        }

        Demand(scope, schemaId, field.Name);
        if (field.SubAttributes.IsEmpty)
        {
            return;
        }

        (JsonElement Before, JsonElement After)[]? owners = null;
        foreach (var child in field.SubAttributes)
        {
            if (child.Mutability == ScimMutability.ReadOnly
                || scope.CanWriteField(schemaId, field.Name + "." + child.Name))
            {
                continue;
            }

            owners ??= Owners(field, before, after, evaluator, patch, prefix + "/" + field.Name)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            if (owners.Any(pair => !ScimValueEquality.Equal(
                child,
                pair.Before.MemberOrDefault(child.Name),
                pair.After.MemberOrDefault(child.Name),
                evaluator)))
            {
                throw Forbidden();
            }
        }
    }

    internal static IEnumerable<(JsonElement Before, JsonElement After)> Owners(
        ScimAttributeDefinition field,
        JsonElement before,
        JsonElement after,
        ScimFilterEvaluator evaluator,
        ScimPatchResult? patch,
        string pointer,
        int?[]? retainedListOwners = null
    )
    {
        if (!field.MultiValued)
        {
            yield return (before, after);
            yield break;
        }

        if (before.ValueKind != JsonValueKind.Array)
        {
            if (after.ValueKind == JsonValueKind.Array)
            {
                foreach (var added in after.EnumerateArray())
                {
                    yield return (default, added);
                }
            }

            yield break;
        }

        if (after.ValueKind != JsonValueKind.Array)
        {
            foreach (var removed in before.EnumerateArray())
            {
                yield return (removed, default);
            }

            yield break;
        }

        var matches = MatchElements(
            field,
            before,
            after,
            evaluator,
            patch,
            pointer,
            retainedListOwners);

        var old = before
            .EnumerateArray()
            .ToArray();

        var current = after
            .EnumerateArray()
            .ToArray();

        var retained = new bool[old.Length];
        for (var index = 0; index < current.Length; index++)
        {
            if (matches[index] is { } original)
            {
                retained[original] = true;
                yield return (old[original], current[index]);
            }
            else
            {
                yield return (default, current[index]);
            }
        }

        for (var index = 0; index < old.Length; index++)
        {
            if (!retained[index])
            {
                yield return (old[index], default);
            }
        }
    }

    /// <summary>Gets the index of the stored element each new list element continues, or null for a new one.</summary>
    private static int?[] MatchElements(
        ScimAttributeDefinition field,
        JsonElement before,
        JsonElement after,
        ScimFilterEvaluator evaluator,
        ScimPatchResult? patch,
        string pointer,
        int?[]? retainedListOwners
    )
    {
        var matches = retainedListOwners
            ?? ScimReplacementOwners.Resolve(field, before, after, evaluator, unmatchedOnAmbiguity: true);

        patch?.BindRetainedOwners(
            pointer,
            field,
            before
                .EnumerateArray()
                .ToArray(),
            after
                .EnumerateArray()
                .ToArray(),
            matches,
            evaluator);

        return matches;
    }

    private static ScimProtocolException Forbidden() => new(
        ScimHttpStatusCodes.Forbidden,
        null,
        "Attribute write denied.");

    private static void Demand(
        ScimProvisioningScope scope,
        string schema,
        string path
    )
    {
        if (!scope.CanWriteField(schema, path))
        {
            throw Forbidden();
        }
    }
}
