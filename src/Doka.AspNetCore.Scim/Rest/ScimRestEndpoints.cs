namespace Doka.AspNetCore.Scim.Rest;

/// <summary>
///     Maps the REST channel of ADR D-054: records in the customer format below <c>/{prefix}/users/{key}</c> and
/// <c>/{prefix}/groups/{key}</c>, lists of them on <c>/{prefix}/users</c> and <c>/{prefix}/groups</c>, JSON merge
///     patches, problem details and idempotent writes.
/// </summary>
[PublicAPI]
public static class ScimRestEndpoints
{
    private const string MergePatchMediaType = "application/merge-patch+json";

    /// <summary>Maps the record and list routes of a REST channel, which run through the SCIM operations.</summary>
    /// <param name="endpoints">The route builder.</param>
    /// <param name="channel">The REST channel.</param>
    /// <param name="maxBodyBytes">The largest request body a record route accepts.</param>
    public static void MapScimRest(
        this IEndpointRouteBuilder endpoints,
        ScimRestChannelOptions channel,
        int maxBodyBytes = 1024 * 1024
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBodyBytes);
        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimRest));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimRest));
        new ScimHostPrerequisites(endpoints, nameof(MapScimRest))
            .ResourceStore()
            .IdempotencyStore()
            .ProvisioningAccess()
            .ClientAgreements();

        ScimRestResource[] resources = [.. new[] { channel.Users, channel.Groups }.OfType<ScimRestResource>()];
        var catalog = new ScimResourceCatalog(resources.Select(resource => resource.Type));
        var routes = ScimAccessAudit
            .ForEndpoints(endpoints)
            .MapGroup("/" + channel.Prefix)
            .WithMetadata(
                catalog,
                catalog.Schemas,
                new ScimBodyLimit(maxBodyBytes),
                ScimChallenge.WithoutBasic.Instance,
                ProblemDetailErrors.Instance)
            .DisableCookieRedirect();

        foreach (var resource in resources)
        {
            var collection = resource == channel.Users
                ? "/users"
                : "/groups";

            var route = new Route(channel, resource, catalog, maxBodyBytes);

            // WHY: The handler reads the key itself, because a request without one takes the same path. Binding the
            // parameter would turn the route into a described API endpoint in the OpenAPI document of the host.
            // ReSharper disable once RouteTemplates.RouteParameterIsNotPassedToMethod
            routes.Map(collection + "/{key}", http => HandleAsync(http, route, false));
            routes.Map(collection, http => HandleAsync(http, route, true));
        }
    }

    private static async Task HandleAsync(
        HttpContext http,
        Route route,
        bool list
    )
    {
        http.Response.Headers.CacheControl = "no-store";
        ScimRestOutcome? outcome;
        try
        {
            outcome = await RunAsync(http, route, list)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (!http.Response.HasStarted)
        {
            outcome = error.Status == ScimHttpStatusCodes.InternalServerError
                ? ScimRestProblem.Create(error.Status, ScimFailureAdvice.Report(http, error.Message))
                : ScimRestProblem.From(error, route.Channel);
        }
        catch (Exception error) when (ScimHttpResponse.CanReportDatabaseFailure(http, error))
        {
            outcome = ScimRestProblem.Create(
                ScimHttpStatusCodes.InternalServerError,
                ScimFailureAdvice.Report(http, "The request could not be completed."));
        }

        if (outcome is not null)
        {
            await WriteAsync(http, outcome)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Runs the request, or returns null when the authentication challenge already answered it.</summary>
    private static async Task<ScimRestOutcome?> RunAsync(
        HttpContext http,
        Route route,
        bool list
    )
    {
        var (channel, resource, catalog, maxBodyBytes) = route;
        if (http.User.Identities.All(identity => !identity.IsAuthenticated))
        {
            await http
                .ChallengeAsync()
                .ConfigureAwait(false);

            return http.Response is { HasStarted: false, StatusCode: ScimHttpStatusCodes.Unauthorized }
                ? ScimRestProblem.Create(ScimHttpStatusCodes.Unauthorized, "Authentication required.")
                : null;
        }

        var method = http.Request.Method;

        // WHY: The channel has no partial PUT; a range would otherwise be stored as the whole record.
        // https://www.rfc-editor.org/rfc/rfc9110#section-14.5
        if (!list
            && method == ScimHttpMethods.Put
            && http.Request.Headers.ContentRange.Count > 0)
        {
            return ScimRestProblem.Create(ScimHttpStatusCodes.BadRequest, "A PUT with Content-Range is not supported.");
        }

        var services = http.RequestServices;
        var request = new ScimRestRequest
        {
            Channel = channel,
            Resource = resource,
            Key = http.Request.RouteValues["key"] as string ?? string.Empty,
            Query = list
                ? ScimSearchTarget
                    .Parameters(http.Request.QueryString)
                    .ToArray()
                : null,
            ReadCursorBudget =
                (limit, maximumCursorBytes) => ScimSearchTarget.CursorBudget(http.Request, limit, maximumCursorBytes),
            Method = method,
            CorrelationId = ScimRequestCorrelation
                .For(http)
                .Id,
            Conditions = ScimRequestConditions.Fields(http.Request.Headers),
            IdempotencyKey = http.Request.Headers.TryGetValue("Idempotency-Key", out var keys)
                ? keys
                    .OfType<string>()
                    .ToArray()
                : null,
            CheckContent = () => CheckContent(http.Request, method, maxBodyBytes),
            ReadBodyAsync = cancellationToken => ReadBodyAsync(http.Request, maxBodyBytes, cancellationToken),
            CreateContext = operation =>
            {
                var context = new ScimOperationContext(http.User, services, operation) { Catalog = catalog };

                // WHY: Host policies that the core calls with the operation context read the request through it,
                // and the access audit of the request collects the scope and effect of every operation.
                context.Set(http);
                context.Set(
                    ScimHttpOperationContext
                        .For(http)
                        .Get<ScimAccessEvidence>());

                return context;
            },
            Admission = () => ScimAdmission.For(http),
            BodyLimits = ScimRequestBodyOptions.LimitsFor,
            MaximumRequestTargetBytes = services.GetService<ScimRequestTargetOptions>()
                    ?.MaximumBytes
                ?? ScimRequestTargetOptions.DefaultMaximumBytes,
            ResponseStarted = () => http.Response.HasStarted,
            RateLimiter = () => ScimNativeSearchLimiter.For(services),
            Logger = type => ScimSearchLogCategory.Logger(services, type),
            IsKeyRevoked = keyId => services
                    .GetService<IKeyManager>()
                    ?.GetAllKeys()
                    .Any(key => key.KeyId == keyId && key.IsRevoked)
                == true,
        };

        return await ScimRestOperation
            .ExecuteAsync(request, http.RequestAborted)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Requires a record as application/json, or a merge patch as application/merge-patch+json, in supported
    ///     content codings and with a declared length within the limit.
    /// </summary>
    private static void CheckContent(
        HttpRequest request,
        string method,
        int limit
    )
    {
        var expected = method == ScimHttpMethods.Patch
            ? MergePatchMediaType
            : "application/json";

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            || !type.MediaType.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            request.HttpContext.Response.Headers.Accept = expected;
            if (method == ScimHttpMethods.Patch)
            {
                request.HttpContext.Response.Headers[ScimHttpHeaders.AcceptPatch] = MergePatchMediaType;
            }

            throw new ScimProtocolException(
                ScimHttpStatusCodes.UnsupportedMediaType,
                null,
                "The request media type is unsupported.");
        }

        ScimContentCodings.ReadCodings(request);
        if (request.ContentLength > limit)
        {
            throw ScimContentDecoding.TooLarge(limit);
        }
    }

    private static async Task<ReadOnlyMemory<byte>> ReadBodyAsync(
        HttpRequest request,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var bytes = await ScimIdentityBody
            .ReadContentAsync(request, limit, cancellationToken)
            .ConfigureAwait(false);

        return ScimJsonInput.WithoutPreamble(bytes);
    }

    internal static Task WriteAsync(
        HttpContext http,
        ScimRestOutcome outcome
    )
    {
        var response = http.Response;
        response.StatusCode = outcome.Status;
        if (outcome.Created)
        {
            response.Headers.Location = (http.Request.PathBase + http.Request.Path).ToUriComponent();
        }

        if (outcome.EntityTag is { } tag)
        {
            response.Headers.ETag = tag;
        }

        if (!outcome.Allow.IsEmpty)
        {
            response.Headers.Allow = string.Join(", ", outcome.Allow);

            // WHY: Accept-Patch implies that PATCH is allowed, so only an answer that lists PATCH names the format.
            // https://www.rfc-editor.org/rfc/rfc5789#section-3.1
            if (outcome.Allow.Contains(ScimHttpMethods.Patch))
            {
                response.Headers[ScimHttpHeaders.AcceptPatch] = MergePatchMediaType;
            }
        }

        if (outcome.LastModified is { } modified)
        {
            var headers = response.GetTypedHeaders();
            headers.LastModified = modified;
            headers.Date = outcome.Date;
        }

        if (outcome.Body is not { } body)
        {
            return Task.CompletedTask;
        }

        response.ContentType = outcome.ContentType;
        response.ContentLength = body.Length;
        if (http.Request.Method == ScimHttpMethods.Head)
        {
            return Task.CompletedTask;
        }

        return response
            .Body
            .WriteAsync(body, http.RequestAborted)
            .AsTask();
    }

    /// <summary>Marks an endpoint whose errors are problem details instead of SCIM errors.</summary>
    internal sealed class ProblemDetailErrors
    {
        internal static readonly ProblemDetailErrors Instance = new();
    }

    /// <summary>The channel, collection and limits a route of the channel serves.</summary>
    private sealed record Route(
        ScimRestChannelOptions Channel,
        ScimRestResource Resource,
        ScimResourceCatalog Catalog,
        int MaxBodyBytes
    );
}
