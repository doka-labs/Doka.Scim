namespace Doka.Scim.Protocol.Resources;

/// <summary>Resolves approved duplicate member paths after validating the complete original input.</summary>
[PublicAPI]
public static partial class ScimJsonDuplicateResolution
{
    /// <summary>Uses the qualified choices at canonical JSON pointer paths. An asterisk segment denotes array elements.
    /// Bulk data paths include the method and canonical resource endpoint after the data segment.</summary>
    public static ReadOnlyMemory<byte> Resolve(
        ReadOnlyMemory<byte> original,
        int maximumDepth,
        string method,
        string endpoint,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        IReadOnlyDictionary<string, ScimDuplicateChoice> choices,
        int maximumBulkOperations,
        out int resolved,
        Action<int?>? observeRemoval = null,
        int maximumPatchOperations = ScimPatchParser.DefaultMaximumOperations
    )
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(choices);

        return Resolve(
            original,
            maximumDepth,
            method,
            endpoint,
            types,
            choices,
            maximumBulkOperations,
            out resolved,
            observeRemoval,
            maximumPatchOperations,
            new ScimFilterLimits());
    }

    internal static ReadOnlyMemory<byte> Resolve(
        ReadOnlyMemory<byte> original,
        int maximumDepth,
        string method,
        string endpoint,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        IReadOnlyDictionary<string, ScimDuplicateChoice> choices,
        int maximumBulkOperations,
        out int resolved,
        Action<int?>? observeRemoval,
        int maximumPatchOperations,
        ScimFilterLimits patchPathLimits,
        Func<int, string, ScimResourceTypeDefinition?>? resolveAlias = null
    )
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentException.ThrowIfNullOrEmpty(method);
        ArgumentException.ThrowIfNullOrEmpty(endpoint);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumPatchOperations);
        resolved = 0;
        var rules = choices.ToImmutableDictionary(StringComparer.Ordinal);
        var ancestors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in rules.Keys)
        {
            for (var position = path.IndexOf('/', StringComparison.Ordinal);
                position >= 0;
                position = path.IndexOf('/', position + 1))
            {
                ancestors.Add(path[..position]);
            }
        }

        var shape = endpoint switch
        {
            "/Bulk" => Shape.Bulk,
            _ when endpoint.EndsWith("/.search", StringComparison.Ordinal) => Shape.Search,
            _ when method == ScimHttpMethods.Patch => Shape.Patch,
            _ => Shape.Resource,
        };

        var context = new Context(
            shape,
            types.Count == 1
                ? types[0]
                : null);

        using var document = shape == Shape.Bulk
            ? ScimBulkRequest.ReadEnvelope(original, maximumDepth, maximumBulkOperations, resolveDuplicates: true)
            : ScimJsonInput.Read(original, maximumDepth, checkDuplicateAtDepth: static _ => false);

        if (shape == Shape.Patch
            && ScimJsonInput.CountOperations(document.RootElement) > maximumPatchOperations)
        {
            throw ScimPatchParser.CountLimit();
        }

        var bytes = new ArrayBufferWriter<byte>();
        try
        {
            using var writer = new Utf8JsonWriter(bytes, new JsonWriterOptions { MaxDepth = maximumDepth });
            var rewrite = new Rewrite(
                writer,
                shape,
                rules,
                ancestors,
                types,
                patchPathLimits,
                maximumPatchOperations,
                observeRemoval,
                resolveAlias);

            rewrite.Run(document.RootElement, context);
            resolved = rewrite.Resolved;
            writer.Flush();

            return resolved == 0
                ? original
                : bytes.WrittenMemory.ToArray();
        }
        finally
        {
            bytes.Clear();
        }
    }

    private static string Escape(
        string value
    ) => value
        .Replace("~", "~0", StringComparison.Ordinal)
        .Replace("/", "~1", StringComparison.Ordinal)
        .Replace("*", "~2", StringComparison.Ordinal);

    private static (string Name, Context Child) Describe(
        Context context,
        string name,
        ScimFilterLimits patchPathLimits
    )
    {
        var raw = new Context(Shape.Raw);
        if (context.Form == Shape.Raw)
        {
            return (name, raw);
        }

        if (context is { Form: Shape.Assignments, Type: { } patchType })
        {
            return DescribeAssignment(patchType, name, patchPathLimits, raw);
        }

        if (context is { Form: Shape.Resource, Type: { } type })
        {
            return DescribeResourceMember(context, type, name, raw);
        }

        string[] known = context.Form switch
        {
            Shape.Bulk => [ScimAttributeNames.Schemas, ScimMessageMembers.Operations, ScimMessageMembers.FailOnErrors],
            Shape.Patch => [ScimAttributeNames.Schemas, ScimMessageMembers.Operations],
            Shape.BulkOperation =>
            [
                ScimMessageMembers.Method, ScimMessageMembers.Path, ScimMessageMembers.BulkId, ScimMessageMembers.Data,
                ScimMessageMembers.Version,
            ],
            Shape.PatchOperation => [ScimMessageMembers.Op, ScimMessageMembers.Path, ScimMessageMembers.Value],
            Shape.Search =>
            [
                ScimAttributeNames.Schemas, ScimMessageMembers.Attributes, ScimMessageMembers.ExcludedAttributes,
                ScimMessageMembers.Filter, ScimMessageMembers.SortBy, ScimMessageMembers.SortOrder,
                ScimMessageMembers.StartIndex, ScimMessageMembers.Count,
                ScimMessageMembers.Cursor,
            ],
            _ => [],
        };

        var canonical = Array.Find(
            known,
            candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase));

        if (canonical is null)
        {
            return (UnknownName(name), raw);
        }

        if (canonical != ScimMessageMembers.Operations)
        {
            return (canonical, raw);
        }

        var form = context.Form == Shape.Bulk
            ? Shape.BulkOperation
            : Shape.PatchOperation;

        return (canonical, new Context(form, context.Type));
    }

    private static (string Name, Context Child) DescribeAssignment(
        ScimResourceTypeDefinition patchType,
        string name,
        ScimFilterLimits patchPathLimits,
        Context raw
    )
    {
        var extension = patchType.Extensions.FirstOrDefault(e => e.Schema.Id == name);
        if (extension is not null)
        {
            return (extension.Schema.Id, new Context(Shape.Resource, patchType, extension.Schema));
        }

        try
        {
            var path = ScimPatchPathResolver.Resolve(name, patchType, patchPathLimits, false);
            var field = path.Child ?? path.Parent;
            var schema = patchType.Extensions.FirstOrDefault(e => e.Schema.Id == path.SchemaId)
                    ?.Schema
                ?? patchType.BaseSchema;

            var suffix = path.Child is null
                ? ""
                : "." + path.Child.Name;

            return (path.SchemaId + ":" + path.Parent.Name + suffix, field.Type == ScimAttributeType.Complex
                ? new Context(Shape.Resource, patchType, schema, field)
                : raw);
        }
        catch (ScimProtocolException)
        {
            return (name, raw);
        }
    }

    private static (string Name, Context Child) DescribeResourceMember(
        Context context,
        ScimResourceTypeDefinition type,
        string name,
        Context raw
    )
    {
        var schema = context.Schema ?? type.BaseSchema;
        ScimSchemaDefinition? nested = null;
        if (context.Field is null
            && context.Schema is null)
        {
            nested = type.Extensions.FirstOrDefault(e => e.Schema.Id == name)
                ?.Schema;
        }

        if (context.Field is null
            && nested is null)
        {
            ScimDeviceSchemas.TryGetBlePairingMethod(schema, name, out nested);
        }

        if (nested is not null)
        {
            return (nested.Id, new Context(Shape.Resource, type, nested));
        }

        ScimAttributeDefinition? field;
        bool found;
        if (context.Field is not null)
        {
            found = context.Field.TryGetSubAttribute(name, out field);
        }
        else if (context.Schema is null)
        {
            found = type.TryResolveAttribute(null, name, null, out field);
        }
        else
        {
            found = schema.TryGetAttribute(name, out field);
        }

        if (found && field is not null)
        {
            return (field.Name, field.Type == ScimAttributeType.Complex
                ? new Context(Shape.Resource, type, schema, field)
                : raw);
        }

        return (UnknownName(name), raw);
    }

    private static string UnknownName(
        string name
    ) => ScimAttributeName.IsValid(name)
        ? name.ToUpperInvariant()
        : name;

    private enum Shape { Opaque, Raw, Resource, Patch, PatchOperation, Assignments, Search, Bulk, BulkOperation }

    private sealed record Context(
        Shape Form,
        ScimResourceTypeDefinition? Type = null,
        ScimSchemaDefinition? Schema = null,
        ScimAttributeDefinition? Field = null
    );

    private sealed record Member(
        JsonProperty Property,
        string Name,
        string Path,
        Context Child
    );

    private sealed record Visit(
        JsonElement Value,
        Context Context,
        string Path,
        string? Name = null,
        JsonTokenType End = JsonTokenType.None,
        int? BulkIndex = null,
        JsonElement.ArrayEnumerator Elements = default,
        int NextIndex = 0
    );
}
