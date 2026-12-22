namespace Doka.Scim.Protocol.Importing;

/// <summary>Runs the SCIM searches of a channel that addresses its records by a customer key.</summary>
internal static class ScimChannelSearch
{
    private const string MediaType = "application/scim+json";

    /// <summary>
    ///     Resolves a customer key through a SCIM search with <c>eq</c> on the key attribute: the id of the one
    ///     match, null when nothing matches, or an ambiguous result for several matches.
    /// </summary>
    internal static async Task<ScimKeyMatch> FindAsync(
        ScimChannelCalls calls,
        ScimResourceTypeDefinition type,
        ScimChannelKey key,
        string value,
        CancellationToken cancellationToken
    )
    {
        var page = await SearchAsync(
                calls,
                type,
                [
                    KeyValuePair.Create(ScimMessageMembers.Filter, key.Filter(value)),
                    KeyValuePair.Create(ScimMessageMembers.Attributes, ScimAttributeNames.Id),

                    // WHY: A second match is enough to tell that the key is ambiguous.
                    KeyValuePair.Create(ScimMessageMembers.Count, "2"),
                ],
                cancellationToken,
                key)
            .ConfigureAwait(false);

        var ids = Ids(page);

        return ids.Length > 1
            || page[ScimMessageMembers.TotalResults]
                ?.GetValue<int>()
            > 1
                ? new ScimKeyMatch(null, true)
                : new ScimKeyMatch(ids.SingleOrDefault(), false);
    }

    /// <summary>
    ///     Lists every resource of a type the channel can see, with the given attributes and the key, which the
    ///     channel reads for key resolution without a read grant.
    /// </summary>
    internal static async Task<List<JsonObject>> ListAsync(
        ScimChannelCalls calls,
        ScimResourceTypeDefinition type,
        ScimChannelKey key,
        string attributes,
        CancellationToken cancellationToken
    )
    {
        List<JsonObject> resources = [];
        while (true)
        {
            var page = await SearchAsync(
                    calls,
                    type,
                    [
                        KeyValuePair.Create(ScimMessageMembers.Attributes, attributes),
                        KeyValuePair.Create(
                            ScimMessageMembers.StartIndex,
                            (resources.Count + 1).ToString(CultureInfo.InvariantCulture)),
                    ],
                    cancellationToken,
                    key)
                .ConfigureAwait(false);

            var found = (page[ScimMessageMembers.Resources] as JsonArray ?? [])
                .OfType<JsonObject>()
                .ToList();

            resources.AddRange(found);
            if (found.Count == 0
                || resources.Count
                >= (page[ScimMessageMembers.TotalResults]
                        ?.GetValue<int>()
                    ?? 0))
            {
                return resources;
            }
        }
    }

    /// <summary>
    ///     Reads one page of a search of the channel. The key is resolvable, so the page carries it although the
    ///     channel has no read grant on it.
    /// </summary>
    /// <param name="calls">What the SCIM operations need from the host.</param>
    /// <param name="type">The searched resource type.</param>
    /// <param name="key">The key attribute of the channel.</param>
    /// <param name="query">The SCIM query parameters.</param>
    /// <param name="cursorBudget">
    ///     Measures the request target and returns the bytes a cursor may take, as
    /// <see cref="ScimSearchOperationRequest.ReadCursorBudget" /> does; null allows the largest cursor.
    /// </param>
    /// <param name="cancellationToken">Cancels the search.</param>
    internal static Task<JsonObject> PageAsync(
        ScimChannelCalls calls,
        ScimResourceTypeDefinition type,
        ScimChannelKey key,
        KeyValuePair<string, string>[] query,
        Func<int, int, int>? cursorBudget,
        CancellationToken cancellationToken
    ) => SearchAsync(calls, type, query, cancellationToken, key, cursorBudget);

    /// <summary>Reads the ids of the resources of a list response.</summary>
    private static string[] Ids(
        JsonObject page
    ) => (page[ScimMessageMembers.Resources] as JsonArray ?? [])
        .Select(match => (match as JsonObject)?[ScimAttributeNames.Id]
            ?.GetValue<string>()
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The search returned a match without an id."))
        .ToArray();

    private static async Task<JsonObject> SearchAsync(
        ScimChannelCalls calls,
        ScimResourceTypeDefinition type,
        KeyValuePair<string, string>[] query,
        CancellationToken cancellationToken,
        ScimChannelKey? key = null,
        Func<int, int, int>? cursorBudget = null
    )
    {
        var search = new ScimSearchOperationRequest
        {
            Path = type.Endpoint,
            Types = [type],
            MaximumBodyBytes = 1,
            IsPost = false,
            MediaType = MediaType,
            MaximumRequestTargetBytes = calls.MaximumRequestTargetBytes,
            UriFilters = null,
            Conditions = ScimConditionFields.None,
            ReadCursorBudget = cursorBudget ?? ((_, maximumCursorBytes) => maximumCursorBytes),
            ReadBodyAsync = (_, _) => throw new InvalidOperationException("A channel search has no body."),
            ReadQuery = () => query,
            ReadProjection = (_, values) => ScimSearchRequest.SplitProjection(values),
            BodyLimits = calls.BodyLimits,
            Admission = calls.Admission,
            ResponseStarted = calls.ResponseStarted,
            IsKeyRevoked = calls.IsKeyRevoked,
            RateLimiter = calls.RateLimiter,
            Logger = calls.Logger,
        };

        var context = calls.CreateContext(ScimHttpMethods.Get);

        // WHY: The key attribute is configuration of the channel, not data it reads: the search may filter on it
        // although the channel has no read grant on it, and returns only the ids.
        context.ResolvableKey = key is null
            ? null
            : key.Names;

        var outcome = await ScimSearchOperation
            .ExecuteAsync(context, search, cancellationToken)
            .ConfigureAwait(false);

        return (outcome.Body is { } body
                ? JsonNode.Parse(body) as JsonObject
                : null)
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The search returned no list response.");
    }
}
