namespace Doka.Scim.Protocol.Resources;

public static partial class ScimResourceInputValidator
{
    internal static ScimResourceInput ApplyProtectedServerValues(
        ScimResourceTypeDefinition type,
        JsonElement submitted,
        IReadOnlyDictionary<string, JsonElement> assignments,
        Func<string, bool> hasProtectedValue,
        ScimFilterEvaluator evaluator,
        bool fillMissingOnly = false,
        IReadOnlySet<string>? newOwnerPaths = null
    )
    {
        if (assignments.Count == 0)
        {
            ValidateServerValues(type, submitted, hasProtectedValue, evaluator);
            return new ScimResourceInput(submitted, []);
        }

        var body = submitted.Deserialize<JsonObject>()
            ?? throw new InvalidOperationException("Expected a resource object.");

        var binder = new Binder(
            type,
            evaluator: evaluator,
            preserveServerFields: true,
            assignedReferences: evaluator.References,
            serverAssignment: true);

        var writer = new ServerValueWriter(
            type,
            body,
            binder,
            assignments,
            hasProtectedValue,
            fillMissingOnly,
            newOwnerPaths);

        foreach (var (pointer, value) in assignments)
        {
            if (!IsWithinPrivateParent(type, pointer))
            {
                writer.Assign(pointer, value);
            }
        }

        try
        {
            ValidateServerValues(type, JsonSerializer.SerializeToElement(body), hasProtectedValue, evaluator);
        }
        catch (ScimProtocolException)
        {
            throw InvalidServerValues();
        }

        return writer.Finish();
    }

    internal static bool NeedsServerValues(
        ScimResourceTypeDefinition type,
        JsonElement state,
        Func<string, bool> hasProtectedValue
    ) => Inspect(type, state, hasProtectedValue, null);

    internal static void ValidateServerValues(
        ScimResourceTypeDefinition type,
        JsonElement state,
        Func<string, bool> hasProtectedValue,
        ScimFilterEvaluator evaluator
    )
    {
        if (Inspect(type, state, hasProtectedValue, evaluator))
        {
            throw InvalidServerValues();
        }
    }

    private static bool Inspect(
        ScimResourceTypeDefinition type,
        JsonElement state,
        Func<string, bool> hasProtectedValue,
        ScimFilterEvaluator? evaluator
    )
    {
        var binder = evaluator is null
            ? null
            : new Binder(
                type,
                hasProtectedValue,
                evaluator,
                preserveServerFields: true,
                assignedReferences: evaluator.References);

        var inspection = new ServerValueInspection(binder, evaluator, hasProtectedValue);
        if (IsCustomSchema(type.BaseSchema)
            && inspection.Missing(type.BaseSchema, type.BaseSchema.Attributes, state, "", true))
        {
            return true;
        }

        foreach (var item in type.Extensions)
        {
            var schema = item.Schema;
            if (!IsCustomSchema(schema)
                || state
                    .GetProperty(ScimAttributeNames.Schemas)
                    .EnumerateArray()
                    .All(id => !id.ValueEquals(schema.Id)))
            {
                continue;
            }

            state.TryGetProperty(schema.Id, out var owner);
            if (inspection.Missing(schema, schema.Attributes, owner, "/" + EscapeServerSegment(schema.Id), false))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCustomSchema(
        ScimSchemaDefinition schema
    ) => !ScimStandardSchemas.Registry.TryResolveSchemaPrefix(schema.Id, out _);

    private static string EscapeServerSegment(
        string value
    ) => value
        .Replace("~", "~0", StringComparison.Ordinal)
        .Replace("/", "~1", StringComparison.Ordinal);

    private static ScimProtocolException InvalidServerValues() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The authoritative resource attributes are unavailable.");
}
