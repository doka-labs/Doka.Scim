namespace Doka.Scim.Protocol.Rest;

internal static partial class ScimRestOperation
{
    /// <summary>The member of a list answer that carries the records of the page.</summary>
    private const string RecordsMember = "records";

    private static readonly ImmutableArray<string> s_collectionMethods =
        [ScimHttpMethods.Get, ScimHttpMethods.Head, ScimHttpMethods.Options];

    /// <summary>
    ///     Answers a request to the collection: GET and HEAD list one page of records, OPTIONS names the methods of
    ///     the collection, and any other recognized method receives 405.
    /// </summary>
    private static async Task<ScimRestOutcome> ListAsync(
        ScimRestRequest request,
        IReadOnlyList<KeyValuePair<string, string>> parameters,
        CancellationToken cancellationToken
    )
    {
        switch (request.Method)
        {
            case ScimHttpMethods.Get or ScimHttpMethods.Head:
                break;
            case ScimHttpMethods.Options:
                return new ScimRestOutcome
                {
                    Status = ScimHttpStatusCodes.NoContent,
                    Allow = s_collectionMethods,
                };
            default:
                return ScimRestProblem.Create(ScimHttpStatusCodes.MethodNotAllowed, "Method not allowed.") with
                {
                    Allow = s_collectionMethods,
                };
        }

        var resource = request.Resource;
        var context = request.Context(ScimHttpMethods.Get);

        // WHY: The list refuses a filter or sort on a field the channel may not read, which the SCIM search would
        // evaluate as false; the search grant tells which fields the channel reads.
        var access = await ScimChannelAccessResolver
            .For(context.Services, context.ChannelId, ScimChannelKind.Rest)
            .ResolveAsync(context.Caller, resource.Type, ScimProvisioningOperation.Search, null, cancellationToken)
            .ConfigureAwait(false);

        if (access is null)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
        }

        var query = ScimRestListQuery.Build(resource, parameters, access.CanReadField);
        var page = await ScimChannelSearch
            .PageAsync(request.Calls(), resource.Type, resource.Key, query, request.ReadCursorBudget, cancellationToken)
            .ConfigureAwait(false);

        // WHY: The access, the query and the search decide first; a request they refuse is not a candidate for its
        // conditions.
        // https://www.rfc-editor.org/rfc/rfc9110#section-13.2.1
        if (ScimHttpPreconditions.IsCollectionNotModified(request.Conditions, Clock(request), request.Method))
        {
            return new ScimRestOutcome { Status = ScimHttpStatusCodes.NotModified };
        }

        var found = (page[ScimMessageMembers.Resources] as JsonArray ?? [])
            .OfType<JsonObject>()
            .ToArray();

        var records = new JsonArray();
        foreach (var item in found)
        {
            records.Add(
                await RecordAsync(
                        request,
                        item,
                        resource.Key.Read(item, resource.Type),
                        access.CanReadField,
                        cancellationToken)
                    .ConfigureAwait(false));
        }

        var list = new JsonObject { [RecordsMember] = records };
        if (page[ScimMessageMembers.NextCursor] is { } next)
        {
            list[ScimMessageMembers.NextCursor] = next.DeepClone();
        }

        return new ScimRestOutcome
        {
            Status = ScimHttpStatusCodes.Ok,
            Body = JsonSerializer.SerializeToUtf8Bytes(list),
        };
    }
}
