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
                Member(before, extension.Schema.Id),
                Member(after, extension.Schema.Id),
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
            ? "/" + Escape(schema.Id)
            : string.Empty;

        foreach (var field in schema.Attributes)
        {
            CheckField(
                scope,
                schema.Id,
                field,
                Member(before, field.Name),
                Member(after, field.Name),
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
                        Member(Member(before, method.Id), attribute.Name),
                        Member(Member(after, method.Id), attribute.Name),
                        prefix + "/" + Escape(method.Id),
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
                Member(before, external.Name),
                Member(after, external.Name),
                prefix,
                patch,
                evaluator);
        }
    }

    private static string Escape(
        string segment
    ) => segment
        .Replace("~", "~0", StringComparison.Ordinal)
        .Replace("/", "~1", StringComparison.Ordinal);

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
        ScimFilterEvaluator? evaluator
    )
    {
        evaluator ??= new ScimFilterEvaluator(null, scope.ServiceBase, scope.MembershipTypes);
        KeepEqualValues(scope, type.BaseSchema.Id, type.BaseSchema.Attributes, previous, desired, evaluator);
        if (type.TryResolveAttribute(null, ScimAttributeNames.ExternalId, null, out var external))
        {
            KeepEqualValues(scope, type.BaseSchema.Id, [external], previous, desired, evaluator);
        }

        foreach (var extension in type.Extensions)
        {
            if (previous[extension.Schema.Id] is JsonObject before
                && desired[extension.Schema.Id] is JsonObject after)
            {
                KeepEqualValues(scope, extension.Schema.Id, extension.Schema.Attributes, before, after, evaluator);
            }
        }
    }

    private static void KeepEqualValues(
        ScimProvisioningScope scope,
        string schema,
        IEnumerable<ScimAttributeDefinition> fields,
        JsonObject previous,
        JsonObject desired,
        ScimFilterEvaluator evaluator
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
                if (ScimReplacement.Equal(
                    field,
                    JsonSerializer.SerializeToElement(stored),
                    JsonSerializer.SerializeToElement(current),
                    evaluator))
                {
                    desired[field.Name] = stored.DeepClone();
                }

                continue;
            }

            if (field is { MultiValued: false, Type: ScimAttributeType.Complex }
                && stored is JsonObject storedObject
                && current is JsonObject currentObject)
            {
                foreach (var child in field.SubAttributes)
                {
                    if (child.Mutability != ScimMutability.ReadOnly
                        && !scope.CanWriteField(schema, field.Name + "." + child.Name)
                        && storedObject[child.Name] is { } storedChild
                        && currentObject[child.Name] is { } currentChild
                        && ScimReplacement.Equal(
                            child,
                            JsonSerializer.SerializeToElement(storedChild),
                            JsonSerializer.SerializeToElement(currentChild),
                            evaluator))
                    {
                        currentObject[child.Name] = storedChild.DeepClone();
                    }
                }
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
        if (ScimReplacement.Equal(field, before, after, evaluator))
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

            if (owners.Any(pair => !ScimReplacement.Equal(
                child,
                Member(pair.Before, child.Name),
                Member(pair.After, child.Name),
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

        var matches = retainedListOwners
            ?? ScimReplacementOwners.Resolve(field, before, after, evaluator, unmatchedOnAmbiguity: true);

        var old = before
            .EnumerateArray()
            .ToArray();

        var current = after
            .EnumerateArray()
            .ToArray();

        if (patch is not null)
        {
            patch.BindRetainedOwners(pointer, field, old, current, matches, evaluator);
        }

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

    private static JsonElement Member(
        JsonElement element,
        string name
    ) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child)
        ? child
        : default;
}
