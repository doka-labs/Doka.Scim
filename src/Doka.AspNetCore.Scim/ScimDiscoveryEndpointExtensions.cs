namespace Doka.AspNetCore.Scim;

/// <summary>Maps SCIM discovery within the host's route group.</summary>
[PublicAPI]
public static partial class ScimDiscoveryEndpointExtensions
{
    // WHY: The mapping entry points stay classic extension methods. An extension block adds a public
    // compiler-generated marker type whose marker method takes the receiver as its first parameter, so reflection
    // over the public mapping methods of the assembly would report it as one more entry point.

    /// <summary>
    ///     Maps the three discovery routes and the generated help page. The service configuration and the help page
    ///     always accept anonymous requests; the schema and resource type routes require authentication unless
    ///     opened individually, and the help page shows their content to anonymous callers only then.
    /// </summary>
    /// <remarks>
    ///     The help page is served at <c>ServiceProviderConfig/help</c> and linked as <c>documentationUri</c> where the
    ///     host sets no documentation reference. A registered <see cref="ScimHelpOptions" /> can switch it off.
    /// </remarks>
    public static void MapScimDiscovery(
        this IEndpointRouteBuilder endpoints,
        bool allowAnonymousSchemas = false,
        bool allowAnonymousResourceTypes = false
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimDiscovery));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimDiscovery));
        new ScimHostPrerequisites(endpoints, nameof(MapScimDiscovery)).DiscoveryAccess();
        var routes = ScimAccessAudit.ForEndpoints(endpoints);
        MapCollection(routes, ScimDiscoveryEndpoint.Schemas, allowAnonymousSchemas);
        MapCollection(routes, ScimDiscoveryEndpoint.ResourceTypes, allowAnonymousResourceTypes);
        var help = HelpEnabled(endpoints.ServiceProvider);

        // WHY: RFC 7643 section 5 says the authenticationSchemes SHOULD be publicly accessible without prior
        // authentication, so no host option protects the service configuration.
        // https://www.rfc-editor.org/rfc/rfc7643#section-5
        routes
            .Map(
                "/ServiceProviderConfig",
                http => HandleAsync(
                    http,
                    new ScimDiscoveryRoute(ScimDiscoveryEndpoint.ServiceProviderConfig, null, true, help)))
            .DisableCookieRedirect();

        if (help)
        {
            routes
                .Map(
                    "/" + ScimHelpOperation.Path,
                    http => HandleHelpAsync(http, allowAnonymousSchemas, allowAnonymousResourceTypes))
                .WithMetadata(ScimHelpRoute.Instance)
                .DisableCookieRedirect();
        }
    }

    /// <summary>
    ///     Maps only the schema collection and individual descriptions. Authentication is required by default.
    /// </summary>
    public static void MapScimSchemas(
        this IEndpointRouteBuilder endpoints,
        bool allowAnonymous = false
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimSchemas));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimSchemas));
        new ScimHostPrerequisites(endpoints, nameof(MapScimSchemas)).DiscoveryAccess();
        MapCollection(ScimAccessAudit.ForEndpoints(endpoints), ScimDiscoveryEndpoint.Schemas, allowAnonymous);
    }

    private static void MapCollection(
        IEndpointRouteBuilder endpoints,
        ScimDiscoveryEndpoint endpoint,
        bool allowAnonymous
    )
    {
        var routes = endpoints
            .MapGroup("/" + endpoint)
            .DisableCookieRedirect();

        routes.Map("", http => HandleAsync(http, new ScimDiscoveryRoute(endpoint, null, allowAnonymous, false)));
        routes.Map(
            "/{id}",
            (HttpContext http, string id) => HandleAsync(
                http,
                new ScimDiscoveryRoute(endpoint, id, allowAnonymous, false)));
    }

    private static async Task HandleAsync(
        HttpContext http,
        ScimDiscoveryRoute route
    )
    {
        http.Response.Headers.CacheControl = "no-store";
        try
        {
            await DispatchAsync(http, route)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (!http.Response.HasStarted)
        {
            await ScimHttpResponse
                .ErrorAsync(http, error.Status, error.Message, error.ScimType)
                .ConfigureAwait(false);
        }
    }

    private static async Task DispatchAsync(
        HttpContext http,
        ScimDiscoveryRoute route
    )
    {
        if (!route.AllowAnonymous
            && http.User.Identities.All(identity => !identity.IsAuthenticated))
        {
            await http
                .ChallengeAsync()
                .ConfigureAwait(false);

            if (http.Response is { HasStarted: false, StatusCode: StatusCodes.Status401Unauthorized })
            {
                await ScimHttpResponse
                    .ErrorAsync(http, StatusCodes.Status401Unauthorized, "Authentication required.")
                    .ConfigureAwait(false);
            }

            return;
        }

        var context = ScimHttpOperationContext.For(http);
        var request = new ScimDiscoveryRequest
        {
            Endpoint = route.Endpoint,
            Id = route.Id,
            Method = http.Request.Method,
            Admission = ScimAdmission.For(http),
            Conditions = ScimRequestConditions.Fields(http.Request.Headers),
            HasFilter = () => http.Request.Query.ContainsKey(ScimMessageMembers.Filter),
            ResolveId = raw => ScimRequestPath.ResolveItem(http, raw),
            Channel = Channel(http, route.Help),
        };

        var outcome = await ScimDiscoveryOperation
            .ExecuteAsync(context, request, http.RequestAborted)
            .ConfigureAwait(false);

        await WriteAsync(http, outcome)
            .ConfigureAwait(false);
    }

    private static async Task WriteAsync(
        HttpContext http,
        ScimDiscoveryOutcome outcome
    )
    {
        if (outcome is { Answer: ScimDiscoveryAnswer.Methods, Allow: { } allow })
        {
            await ScimMethodResponse
                .WriteMethodAsync(http, allow)
                .ConfigureAwait(false);

            return;
        }

        if (outcome.Answer == ScimDiscoveryAnswer.NotModified)
        {
            http.Response.StatusCode = StatusCodes.Status304NotModified;
            http.Response.Headers.AppendCommaSeparatedValues(ScimHttpHeaders.Vary, ScimHttpHeaders.Accept);
        }

        if (outcome.ContentLocation is { } location)
        {
            http.Response.Headers.ContentLocation = location;
        }

        if (outcome.Document is { } document)
        {
            await ScimHttpResponse
                .WriteAsync(http, document)
                .ConfigureAwait(false);
        }
    }

    private static ScimDiscoveryChannel Channel(
        HttpContext http,
        bool help
    )
    {
        var features = http
            .GetEndpoint()
            ?.Metadata
            .GetMetadata<ScimMappedFeatures>();

        return new ScimDiscoveryChannel(
            () => http
                .RequestServices
                .GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(ScimDiscoveryEndpointExtensions)),
            features?.AsyncAccepted,
            features?.ResourceValidators,
            () => ServesResourceItems(http),
            () => BulkServerLimit(http),
            type => ScimSearchLogCategory.Logger(http.RequestServices, type),
            help);
    }

    /// <summary>The discovery read one mapped route serves.</summary>
    /// <param name="Endpoint">The addressed discovery endpoint.</param>
    /// <param name="Id">The raw id of the addressed entry, or null for the endpoint itself.</param>
    /// <param name="AllowAnonymous">Whether the route answers callers without credentials.</param>
    /// <param name="Help">Whether the generated help page is mapped beside the route.</param>
    private sealed record ScimDiscoveryRoute(
        ScimDiscoveryEndpoint Endpoint,
        string? Id,
        bool AllowAnonymous,
        bool Help
    );
}
