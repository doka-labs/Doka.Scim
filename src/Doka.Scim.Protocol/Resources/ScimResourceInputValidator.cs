namespace Doka.Scim.Protocol.Resources;

/// <summary>Binds a complete resource write body to the schema of its trusted endpoint.</summary>
[PublicAPI]
public static partial class ScimResourceInputValidator
{
    /// <summary>
    ///     Validates decoded UTF-8 input for POST or PUT and preserves submitted presence for the write processor.
    /// </summary>
    /// <remarks>
    ///     Comparison with previous immutable values, final state validation and field authorization belong to the
    ///     write transaction.
    /// </remarks>
    public static ScimResourceInput Parse(
        ReadOnlyMemory<byte> utf8,
        ScimResourceTypeDefinition resourceType,
        int maxDepth = 64
    )
    {
        ArgumentNullException.ThrowIfNull(resourceType);

        return Parse(utf8, resourceType, maxDepth, null, canonicalValues: true);
    }

    internal static ScimResourceInput Parse(
        ReadOnlyMemory<byte> utf8,
        ScimResourceTypeDefinition resourceType,
        int maxDepth,
        Action<string, string>? demandWrite,
        bool canonicalValues,
        bool ignoreCreationPassword = false
    )
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        using var document = ScimJsonInput.Read(utf8, maxDepth);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw ScimJsonInput.Invalid();
        }

        return new Binder(
            resourceType,
            demandWrite: demandWrite,
            canonicalValues: canonicalValues,
            ignoreCreationPassword: ignoreCreationPassword).Bind(document.RootElement);
    }

    /// <summary>
    ///     Validates an isolated registered write-only value, including multi-valued and complex payloads.
    /// </summary>
    public static JsonElement BindPrivateValue(
        ScimResourceTypeDefinition type,
        ScimPrivateFieldPath field,
        JsonElement value
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(field);

        return BindPrivateValue(type, field, value, null);
    }

    internal static JsonElement BindPrivateValue(
        ScimResourceTypeDefinition type,
        ScimPrivateFieldPath field,
        JsonElement value,
        ScimFilterEvaluator? evaluator
    ) => BindPrivateValue(type, field, value, evaluator, false);

    internal static JsonElement BindMergedPrivateValue(
        ScimResourceTypeDefinition type,
        ScimPrivateFieldPath field,
        JsonElement value,
        ScimFilterEvaluator? evaluator
    ) => BindPrivateValue(type, field, value, evaluator, true);

    private static JsonElement BindPrivateValue(
        ScimResourceTypeDefinition type,
        ScimPrivateFieldPath field,
        JsonElement value,
        ScimFilterEvaluator? evaluator,
        bool preserveServerFields
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(field);
        if (value.ValueKind == JsonValueKind.Null
            && !field.Field.Required)
        {
            return value;
        }

        var bound = new Binder(type, evaluator: evaluator, preserveServerFields: preserveServerFields).BindValue(
            field.Schema,
            field.Field,
            value,
            "/" + field.AttributePath.Replace('.', '/'),
            true);

        return JsonSerializer.SerializeToElement(bound);
    }

    internal static JsonElement ValidateDefault(
        ScimResourceTypeDefinition type,
        ScimSchemaDefinition schema,
        ScimAttributeDefinition field,
        JsonElement source
    ) => new Binder(type, hostDefault: true).BindDefault(schema, field, source);

    /// <summary>
    ///     Revalidates the ordinary resource draft against its endpoint while honoring known protected-field presence.
    /// </summary>
    public static ScimResourceInput ParseRedactedState(
        JsonElement state,
        ScimResourceTypeDefinition resourceType,
        Func<string, bool> hasProtectedValue
    )
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(hasProtectedValue);

        return ParseRedactedState(state, resourceType, hasProtectedValue, new ScimFilterEvaluator());
    }

    /// <summary>
    ///     Validates the final write state using the authorized caller's reference base and type declarations.
    /// </summary>
    public static ScimResourceInput ParseRedactedState(
        JsonElement state,
        ScimResourceTypeDefinition resourceType,
        Func<string, bool> hasProtectedValue,
        ScimFilterEvaluator evaluator
    )
    {
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(hasProtectedValue);
        ArgumentNullException.ThrowIfNull(evaluator);
        var bound = BindRedactedState(state, resourceType, hasProtectedValue, evaluator, preserveServerFields: false);
        ValidateManagerIdentity(bound.WritableAttributes, evaluator);

        return bound;
    }

    internal static void ValidateManagerIdentity(
        JsonElement resource,
        ScimFilterEvaluator evaluator
    )
    {
        if (resource.TryGetProperty(ScimIdentitySchemas.EnterpriseUser.Id, out var enterprise)
            && enterprise.ValueKind == JsonValueKind.Object
            && enterprise.TryGetProperty(ScimAttributeNames.Manager, out var manager))
        {
            evaluator.References.ValidateManagerIdentity(manager);
        }
    }

    internal static ScimResourceInput BindRedactedState(
        JsonElement state,
        ScimResourceTypeDefinition resourceType,
        Func<string, bool> hasProtectedValue,
        ScimFilterEvaluator evaluator,
        bool preserveServerFields,
        bool canonicalValues = false
    )
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        ArgumentNullException.ThrowIfNull(resourceType);
        ArgumentNullException.ThrowIfNull(hasProtectedValue);
        if (state.ValueKind != JsonValueKind.Object)
        {
            throw ScimJsonInput.Invalid();
        }

        var validated = new Binder(
            resourceType,
            hasProtectedValue,
            evaluator,
            preserveServerFields: preserveServerFields,
            canonicalValues: canonicalValues).Bind(state);

        if (!validated.GetWriteOnlyValues()
            .IsEmpty)
        {
            throw ScimJsonInput.Invalid();
        }

        return validated;
    }

    internal static void ValidatePatchedState(
        JsonElement state,
        ScimResourceTypeDefinition resourceType,
        Func<string, bool> hasProtectedValue,
        ScimFilterEvaluator evaluator
    ) => BindRedactedState(state, resourceType, hasProtectedValue, evaluator, preserveServerFields: false);

    internal static bool TryBindDeclaredSchemas(
        JsonElement schemas,
        ScimResourceTypeDefinition type,
        Dictionary<string, ScimSchemaDefinition> declared,
        Func<string, bool>? visibleSchema = null
    )
    {
        if (schemas.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var item in schemas.EnumerateArray())
        {
            var id = item.ValueKind == JsonValueKind.String
                ? item.GetString()
                : null;

            var schema = ScimUrnEquivalence.AreEquivalent(id, type.BaseSchema.Id)
                ? type.BaseSchema
                : type.FindExtension(id);

            if (schema is null
                || !ScimUrnEquivalence.AreEquivalent(schema.Id, id))
            {
                return false;
            }

            if (schema != type.BaseSchema
                && visibleSchema?.Invoke(schema.Id) == false)
            {
                continue;
            }

            if (!declared.TryAdd(schema.Id, schema))
            {
                return false;
            }
        }

        foreach (var extension in type.Extensions)
        {
            if (extension.Required
                && !declared.ContainsKey(extension.Schema.Id)
                && (visibleSchema?.Invoke(extension.Schema.Id) ?? true))
            {
                return false;
            }
        }

        return declared.ContainsKey(type.BaseSchema.Id);
    }
}
