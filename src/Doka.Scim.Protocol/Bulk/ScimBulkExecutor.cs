namespace Doka.Scim.Protocol.Bulk;

/// <summary>Executes each operation in its own resource pipeline and preserves request order in the response.</summary>
[PublicAPI]
public static partial class ScimBulkExecutor
{
    /// <summary>Executes the request using the authenticated resource dispatcher and trusted service base.</summary>
    public static async Task<JsonObject> ExecuteAsync(
        ScimBulkRequest request,
        IReadOnlyList<ScimResourceTypeDefinition> resourceTypes,
        Uri serviceBase,
        Func<ScimBulkCommand, CancellationToken, Task<ScimBulkOutcome>> dispatch,
        bool includeSuccessResponses,
        ScimFilterLimits? filterLimits,
        IScimBulkExecution? execution,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(resourceTypes);
        ScimServiceBase.Validate(serviceBase);
        ArgumentNullException.ThrowIfNull(dispatch);
        var root = serviceBase.AbsoluteUri.TrimEnd('/');
        BulkRun run;
        await using (execution is null
            ? null
            : await execution
                .EnterAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            run = new BulkRun(
                request,
                resourceTypes,
                root,
                filterLimits,
                includeSuccessResponses,
                dispatch,
                execution);
        }

        foreach (var first in run.Prepared)
        {
            run.Start(first);
            while (run.TryPeek(out var item))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (run.TryRetire(item))
                {
                    continue;
                }

                var thresholdReached = run.ApplyThreshold(item);
                if (run.ScheduleDependency(item))
                {
                    continue;
                }

                await run
                    .ExecuteAsync(item, first, thresholdReached, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return run.Response();
    }

    private static JsonNode? CopyResponse(
        JsonElement body
    ) => body.ValueKind switch
    {
        JsonValueKind.Object => JsonObject.Create(body.Clone()),
        JsonValueKind.Array => JsonArray.Create(body.Clone()),
        _ => JsonValue.Create(body.Clone()),
    };

    private static Work Prepare(
        ScimBulkRequest.Entry entry,
        int index,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        ScimFilterLimits limits,
        ScimBulkRequest request
    )
    {
        var work = new Work
        {
            Entry = entry,
            Index = index,
            Error = entry.Error,
        };

        try
        {
            var path = entry.Path ?? throw ScimBulkRequest.Invalid();
            if (!ScimBulkRequest.IsServicePath(path))
            {
                throw ScimBulkRequest.Invalid();
            }

            var type = ScimBulkRequest.ResolveTarget(entry.Method, path, types, out var lastSlash)
                ?? throw new ScimProtocolException(
                    ScimHttpStatusCodes.NotFound,
                    null,
                    "The target resource endpoint is unavailable.");

            work.Type = type;
            if (entry.Method != ScimHttpMethods.Post)
            {
                var segment = path[(lastSlash + 1)..];
                var id = Uri.UnescapeDataString(segment);
                if (id is "" or "." or ".."
                    || id.Contains('\\')
                    || id.Any(char.IsControl))
                {
                    throw ScimBulkRequest.Invalid();
                }

                work.Id = id;
            }

            if (entry.Error is null)
            {
                var references = new ScimBulkReferences(
                    type,
                    work.Method,
                    entry.Data,
                    limits,
                    request.MaximumJsonDepth,
                    request.Profile);

                work.References = references;
                var ids = references.Dependencies;
                if (work.Id is { } surrogate
                    && ScimBulkReferences.IsSurrogate(surrogate))
                {
                    ids = ids.Prepend(surrogate[7..]);
                }

                work.Dependencies = ids
                    .Distinct(StringComparer.Ordinal)

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
            }
        }
        catch (ScimProtocolException error)
        {
            work.Error ??= error;
        }

        return work;
    }

    private static JsonObject BuildResult(
        ScimBulkRequest.Entry entry,
        int status,
        string? location,
        string? version,
        JsonNode? body
    ) => CreateResult(entry.Method, entry.BulkId, status, location, version, body);

    /// <summary>Creates one original-order result for a synchronous or completed-in-time Bulk operation.</summary>
    public static JsonObject CreateResult(
        string? method,
        string? bulkId,
        int status,
        string? location,
        string? version,
        JsonNode? body
    )
    {
        var node = new JsonObject { [ScimMessageMembers.Status] = status.ToString(CultureInfo.InvariantCulture) };
        if (method is not null)
        {
            node[ScimMessageMembers.Method] = method;
        }

        if (bulkId is not null)
        {
            node[ScimMessageMembers.BulkId] = bulkId;
        }

        if (location is not null)
        {
            node[ScimMessageMembers.Location] = location;
        }

        if (version is not null)
        {
            node[ScimMessageMembers.Version] = version;
        }

        if (body is not null)
        {
            node[ScimMessageMembers.Response] = body;
        }

        return node;
    }

    private sealed class Work
    {
        internal int Index { get; init; }
        internal required ScimBulkRequest.Entry Entry { get; init; }
        internal ScimResourceTypeDefinition? Type { get; set; }
        internal string? Id { get; set; }
        internal ScimBulkReferences? References { get; set; }
        internal string[] Dependencies { get; set; } = [];
        internal Work[]? Component { get; set; }
        internal int NextDependency { get; set; }
        internal ScimProtocolException? Error { get; set; }
        internal JsonObject? Result { get; set; }

        /// <summary>Gets the method of an entry that passed request validation.</summary>
        internal string Method => Entry.Method ?? throw Unprepared();

        /// <summary>Gets the target type of an operation whose path resolved.</summary>
        internal ScimResourceTypeDefinition ResolvedType => Type ?? throw Unprepared();

        /// <summary>Gets the bulkId references of an operation prepared without an error.</summary>
        internal ScimBulkReferences PreparedReferences => References ?? throw Unprepared();

        /// <summary>Gets the bulkId of a create, which request validation requires.</summary>
        internal string ProducerId => Entry.BulkId ?? throw Unprepared();

        internal ScimBulkCommand Command(
            string? id,
            JsonElement? data,
            string? version = null
        ) => new(Method, ResolvedType, id, data, version) { OriginalIndex = Index };

        private static InvalidOperationException Unprepared()
            => new("The Bulk operation lacks a part that its validation guarantees.");
    }
}
