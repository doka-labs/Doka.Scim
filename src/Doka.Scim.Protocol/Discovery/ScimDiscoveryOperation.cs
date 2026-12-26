namespace Doka.Scim.Protocol.Discovery;

/// <summary>Runs one read of the discovery documents without depending on a transport.</summary>
internal static partial class ScimDiscoveryOperation
{
    private const string ReadMethods = "GET, HEAD, OPTIONS";

    /// <summary>Runs the read of the request for an authenticated or admitted anonymous caller.</summary>
    internal static async Task<ScimDiscoveryOutcome> ExecuteAsync(
        ScimOperationContext context,
        ScimDiscoveryRequest request,
        CancellationToken cancellationToken
    )
    {
        // WHY: Discovery asks the host's resolvers and builds its documents like any read, so it holds a permit of
        // the same budget for that work and returns it before the conditions are evaluated and the answer goes out.
        ScimDiscoveryOutcome prepared;
        await using (await ScimAdmissionGuard
            .EnterAsync(context, request.Admission, cancellationToken)
            .ConfigureAwait(false))
        {
            prepared = await PrepareAsync(context, request, cancellationToken)
                .ConfigureAwait(false);
        }

        return prepared.Answer == ScimDiscoveryAnswer.Document
            ? Complete(context, request, prepared)
            : prepared;
    }

    private static async Task<ScimDiscoveryOutcome> PrepareAsync(
        ScimOperationContext context,
        ScimDiscoveryRequest request,
        CancellationToken cancellationToken
    )
    {
        var endpoint = request.Endpoint;
        var resolver = ScimChannelDiscoveryResolver.For(context.Services, context.ChannelId, context.Input);
        var access = await resolver
            .ResolveAsync(context.Caller, endpoint, cancellationToken)
            .ConfigureAwait(false);

        if (access is null)
        {
            throw Missing();
        }

        access = access.ForEndpoint(context.Catalog);
        ScimAccessEvidence.Bind(context, access.TenantId, access.SourceId);
        if (request.Method is not (ScimHttpMethods.Get or ScimHttpMethods.Head))
        {
            return new ScimDiscoveryOutcome
            {
                Answer = ScimDiscoveryAnswer.Methods,
                Allow = ReadMethods,
            };
        }

        if (request.HasFilter())
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "Filtering discovery resources is forbidden.");
        }

        if (endpoint != ScimDiscoveryEndpoint.ServiceProviderConfig)
        {
            return Documents(request, access) with { Access = access };
        }

        // WHY: The document may be built twice, before and after the search narrowing; the unavailable asynchronous
        // mode is reported once per request.
        var reported = false;
        var channel = request.Channel;
        var configuration = ServiceConfiguration(context, channel, access, null, ref reported);
        if (configuration is not null
            && await ScimSearchDiscovery
                .ResolveGrantsAsync(context, access, type => SearchLogger(context, channel, type), cancellationToken)
                .ConfigureAwait(false) is { } grants)
        {
            var current = (await resolver
                .ResolveAsync(context.Caller, endpoint, cancellationToken)
                .ConfigureAwait(false))?.ForEndpoint(context.Catalog);

            if (current is not { HasResourceCatalog: true }
                || current.TenantId != access.TenantId
                || current.SourceId != access.SourceId
                || current.ServiceBase != access.ServiceBase)
            {
                throw Missing();
            }

            configuration = ServiceConfiguration(context, channel, current, grants, ref reported);
            access = current;
        }

        return Found(configuration) with { Access = access };
    }

    /// <summary>Answers with one schema or resource type, or with the list of all the caller may read.</summary>
    private static ScimDiscoveryOutcome Documents(
        ScimDiscoveryRequest request,
        ScimDiscoveryAccess access
    )
    {
        var endpoint = request.Endpoint;
        var id = request.Id is { } raw
            ? request.ResolveId(raw)
            : null;

        if (endpoint == ScimDiscoveryEndpoint.Schemas
            && id is not null)
        {
            var schema = access.Registry.TryResolveSchemaPrefix(id, out var registered)
                && ScimUrnEquivalence.AreEquivalent(registered.Id, id)
                    ? Schema(access, registered)
                    : null;

            return Found(schema);
        }

        if (id is not null)
        {
            return Found(
                ResourceTypes(access, id)
                    .SingleOrDefault());
        }

        var documents = endpoint == ScimDiscoveryEndpoint.Schemas
            ? access
                .Registry
                .Schemas
                .Select(schema => Schema(access, schema))
                .OfType<JsonObject>()
            : ResourceTypes(access, null);

        var resources = new JsonArray(documents.ToArray<JsonNode?>());

        return Found(
            new JsonObject
            {
                [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.ListResponse),
                [ScimMessageMembers.TotalResults] = resources.Count,
                [ScimMessageMembers.Resources] = resources,
            });
    }

    /// <summary>Answers with the document and leaves the conditions to the completion.</summary>
    private static ScimDiscoveryOutcome Found(
        JsonObject? document
    )
    {
        // WHY: RFC 7644 section 4 says the query parameters of section 3.4.2, which include attributes and
        // excludedAttributes in section 3.4.2.5, SHALL be ignored on discovery endpoints, so the document is the
        // caller's authorized representation as built.
        // https://www.rfc-editor.org/rfc/rfc7644#section-4
        if (document is null)
        {
            throw Missing();
        }

        return new ScimDiscoveryOutcome
        {
            Answer = ScimDiscoveryAnswer.Document,
            ContentLocation = document[ScimAttributeNames.Meta]?[ScimAttributeNames.Location] is JsonValue location
                ? location.GetValue<string>()
                : null,
            Document = document,
        };
    }

    private static ScimDiscoveryOutcome Complete(
        ScimOperationContext context,
        ScimDiscoveryRequest request,
        ScimDiscoveryOutcome found
    ) => Precondition(context, request.Conditions, request.Method) switch
    {
        null => found,
        ScimHttpStatusCodes.NotModified => found with
        {
            Answer = ScimDiscoveryAnswer.NotModified,
            Document = null,
        },
        { } status => throw PreconditionFailed(status),
    };

    // WHY: Discovery documents and the help page carry no entity tag, so only the conditions that need none can
    // decide the answer.
    /// <summary>Returns the conditional status of a read of an existing document, or null to answer it.</summary>
    internal static int? Precondition(
        ScimOperationContext context,
        ScimConditionFields conditions,
        string method
    ) => ScimHttpPreconditions
        .Parse(conditions, context.Services.GetService<TimeProvider>() ?? TimeProvider.System)
        .Evaluate(method, true, null, null);

    internal static ScimProtocolException PreconditionFailed(
        int status
    ) => new(status, null, "A request precondition was not met.");

    private static ScimProtocolException Missing() => new(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
}
