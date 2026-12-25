namespace Doka.AspNetCore.Scim.Search;

/// <summary>Maps authenticated SCIM collection GET and POST SearchRequest routes.</summary>
[PublicAPI]
public static class ScimSearchEndpoints
{
    // WHY: The mapping entry points stay classic extension methods. An extension block adds a public
    // compiler-generated marker type whose marker method takes the receiver as its first parameter, so reflection
    // over the public mapping methods of the assembly would report it as one more entry point.

    /// <summary>Maps collection and root searches for all supplied resource types.</summary>
    public static void MapScimSearch(
        this IEndpointRouteBuilder endpoints,
        int maxBodyBytes = 10 * 1024 * 1024,
        IEnumerable<ScimResourceTypeDefinition>? resourceTypes = null,
        bool mapCollectionReads = true
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimSearch));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimSearch));
        new ScimHostPrerequisites(endpoints, nameof(MapScimSearch))
            .ProvisioningAccess()
            .ClientAgreements();

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBodyBytes);
        var types = resourceTypes?.ToArray() ?? [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group];
        var catalog = new ScimResourceCatalog(types);
        MapAll(
            ScimAccessAudit
                .ForEndpoints(endpoints)
                .WithMetadata(catalog, catalog.Schemas),
            types,
            maxBodyBytes,
            mapCollectionReads);
    }

    internal static void MapResourceSearch(
        IEndpointRouteBuilder endpoints,
        ScimResourceTypeDefinition[] types,
        int limit
    ) => MapAll(endpoints, types, limit, mapCollectionReads: false);

    private static void MapAll(
        IEndpointRouteBuilder endpoints,
        ScimResourceTypeDefinition[] types,
        int maxBodyBytes,
        bool mapCollectionReads
    )
    {
        MapRoutes(endpoints, string.Empty, types, maxBodyBytes, mapCollectionReads);
        foreach (var type in types)
        {
            MapRoutes(endpoints, type.Endpoint, [type], maxBodyBytes, mapCollectionReads);
        }
    }

    internal static Task HandleCollectionAsync(
        HttpContext http,
        ScimResourceTypeDefinition type,
        int limit
    ) => HandleAsync(http, type.Endpoint, [type], limit);

    private static void MapRoutes(
        IEndpointRouteBuilder endpoints,
        string path,
        ScimResourceTypeDefinition[] types,
        int limit,
        bool mapCollectionReads
    )
    {
        var group = ScimRequestPath
            .MapCollection(endpoints, path)
            .DisableCookieRedirect();

        if (path.Length == 0 || mapCollectionReads)
        {
            group
                .Map("", ReadAsync)
                .WithMetadata(ScimAuditRoute.Collection);
        }

        group
            .Map("/.search", SearchRequestAsync)
            .WithMetadata(ScimAuditRoute.Search, new ScimBodyLimit(limit));

        Task ReadAsync(
            HttpContext http
        ) => http.Request.Method is ScimHttpMethods.Get or ScimHttpMethods.Head
            ? HandleAsync(http, path, types, limit)
            : ScimMethodResponse.WriteAsync(http, "GET, HEAD, OPTIONS");

        Task SearchRequestAsync(
            HttpContext http
        ) => http.Request.Method == ScimHttpMethods.Post
            ? HandleAsync(http, path, types, limit)
            : ScimMethodResponse.WriteAsync(http, "POST, OPTIONS");
    }

    private static async Task HandleAsync(
        HttpContext http,
        string path,
        ScimResourceTypeDefinition[] types,
        int limit
    )
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!await ScimMethodResponse
            .ChallengeUnlessAuthenticatedAsync(http)
            .ConfigureAwait(false))
        {
            return;
        }

        var context = ScimHttpOperationContext.For(http);
        var request = Request(http, path, types, limit);
        try
        {
            var outcome = await ScimSearchOperation
                .ExecuteAsync(context, request, http.RequestAborted)
                .ConfigureAwait(false);

            await AnswerAsync(http, outcome)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (!http.Response.HasStarted)
        {
            await ScimHttpResponse
                .ErrorAsync(http, error.Status, error.Message, error.ScimType)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (ScimHttpResponse.CanReportDatabaseFailure(http, error))
        {
            await ScimHttpResponse
                .ErrorAsync(http, ScimHttpStatusCodes.InternalServerError, "The search could not be completed.")
                .ConfigureAwait(false);
        }
    }

    /// <summary>Reads the search from the HTTP request into the values and suppliers of the search core.</summary>
    private static ScimSearchOperationRequest Request(
        HttpContext http,
        string path,
        ScimResourceTypeDefinition[] types,
        int limit
    )
    {
        var services = http.RequestServices;

        return new ScimSearchOperationRequest
        {
            Path = path,
            Types = types,
            MaximumBodyBytes = limit,
            IsPost = http.Request.Method == ScimHttpMethods.Post,
            MediaType = ScimHttpResponse.NegotiateMediaType(http.Request),
            MaximumRequestTargetBytes = services.GetService<ScimRequestTargetOptions>()
                    ?.MaximumBytes
                ?? ScimRequestTargetOptions.DefaultMaximumBytes,
            UriFilters = http.Request.Query.TryGetValue(ScimMessageMembers.Filter, out var filters)
                ? filters.Count
                : null,
            Conditions = ScimRequestConditions.Fields(http.Request.Headers),
            ReadCursorBudget =
                (maximumRequestTargetBytes, maximumCursorBytes) => ScimSearchTarget.CursorBudget(
                    http.Request,
                    maximumRequestTargetBytes,
                    maximumCursorBytes),
            ReadBodyAsync =
                (bodyLimit, bodyCancellationToken) => ScimIdentityBody.ReadAsync(
                    http.Request,
                    bodyLimit,
                    bodyCancellationToken),
            ReadQuery = () => ScimSearchTarget.Parameters(http.Request.QueryString),
            ReadProjection = (name, values) => ScimProjectionQuery.Read(http.Request, name, values),
            BodyLimits = ScimRequestBodyOptions.LimitsFor,
            Admission = () => ScimAdmission.For(http),
            ResponseStarted = () => http.Response.HasStarted,
            IsKeyRevoked = keyId => services
                    .GetService<IKeyManager>()
                    ?.GetAllKeys()
                    .Any(key => key.KeyId == keyId && key.IsRevoked)
                == true,
            RateLimiter = () => ScimNativeSearchLimiter.For(services),
            Logger = type => ScimSearchLogCategory.Logger(services, type),
        };
    }

    private static Task AnswerAsync(
        HttpContext http,
        ScimSearchOperationOutcome outcome
    )
    {
        var response = http.Response;
        response.Headers.AppendCommaSeparatedValues(ScimHttpHeaders.Vary, ScimHttpHeaders.Accept);
        if (outcome is not { Answer: ScimSearchOperationAnswer.Page, Body: { } body })
        {
            response.StatusCode = ScimHttpStatusCodes.NotModified;

            return Task.CompletedTask;
        }

        response.ContentType = ScimHttpResponse.NegotiateMediaType(http.Request);
        response.ContentLength = body.Length;

        return http.Request.Method == ScimHttpMethods.Head
            ? Task.CompletedTask
            : response
                .Body
                .WriteAsync(body, http.RequestAborted)
                .AsTask();
    }
}
