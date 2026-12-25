namespace Doka.AspNetCore.Scim.Events;

/// <summary>
///     RFC 8935 push and RFC 8936 poll endpoints with separate scope, durable receipts and current feed permissions.
/// </summary>
[PublicAPI]
public static class ScimSetEndpoints
{
    // WHY: The members extend two receiver types. Two extension blocks in one class raise CA1708 with the
    // current code analyzers, and the public class keeps its name, so these members keep the classic syntax.

    /// <summary>Maps the configured service's dedicated push receiver and poll publisher endpoints.</summary>
    public static void MapScimSetDelivery(
        this IEndpointRouteBuilder endpoints
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimSetDelivery));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimSetDelivery));
        ValidateConfiguration(endpoints.ServiceProvider);
        MapRoutes(ScimAccessAudit.ForEndpoints(endpoints));
    }

    /// <summary>
    ///     Checks security event delivery once the host registered its feed authority and reports whether it is
    ///     served. A host that switched security events off gets no routes.
    /// </summary>
    internal static bool ValidateConfiguration(
        IServiceProvider provider
    )
    {
        var services = provider.GetRequiredService<IServiceProviderIsService>();
        if (!services.IsService(typeof(IScimSetFeedAuthority)))
        {
            return false;
        }

        const string registration = "Call AddScimProvider() on the host's service collection; it registers "
            + "security event delivery.";

        const string store = "Register the durable SET stores with AddScimResourceStore<TContext>() or "
            + "supply the corresponding host store.";

        Require(typeof(ScimSetTransportOptions), registration);
        var options = provider.GetRequiredService<ScimSetTransportOptions>();
        options.Validate();
        if (!options.Enabled)
        {
            return false;
        }

        Require(typeof(ScimSetFeedService), registration);
        Require(typeof(IScimSetStore), store);
        Require(typeof(IScimSetProcessingStore), store);
        Require(typeof(IScimSetTerminationStore), store);
        Require(typeof(IDataProtectionProvider), "Register data protection or call AddScimProvider().");
        Require(typeof(TimeProvider), "Register a time provider or call AddScimProvider().");

        return true;

        void Require(
            Type service,
            string remedy
        )
        {
            if (!services.IsService(service))
            {
                throw new ScimFeatureDiagnostic(
                    ScimFeatureActivation.Delivery,
                    ScimFeatureState.MissingPrerequisite,
                    $"SET endpoint registration requires {service.Name}.",
                    remedy).ConfigurationError();
            }
        }
    }

    internal static void MapRoutes(
        IEndpointRouteBuilder endpoints
    )
    {
        // WHY: Without a feed binding the routes still answer every request with 404, so they read no body.
        var limit = new ScimBodyLimit(services => services.GetService<ScimSetTransportOptions>()
            ?.MaximumBytes);

        // WHY: Every method reaches the handler, so that a wrong one is answered with the SCIM error of the
        // other provider routes, and only after the checks that also precede a POST. The handler refuses an
        // unqualified transport itself with 404, which RFC 8935 and RFC 8936 leave to the receiver and transmitter,
        // so the generic transport check does not answer first.
        endpoints
            .Map("/Events/{feedId}/Push", (HttpContext http, string feedId) => HandleAsync(http, feedId, true))
            .WithMetadata(limit, ScimEndpointGuard.OwnTransportCheck.Instance)
            .DisableCookieRedirect();

        endpoints
            .Map("/Events/{feedId}/Poll", (HttpContext http, string feedId) => HandleAsync(http, feedId, false))
            .WithMetadata(limit, ScimEndpointGuard.OwnTransportCheck.Instance)
            .DisableCookieRedirect();
    }

    private static async Task HandleAsync(
        HttpContext http,
        string feedId,
        bool push
    )
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!ScimFeatureActivation.For(http.RequestServices)
                .Delivers
            || http.RequestServices.GetService<ScimSetFeedService>() is null
            || !await ScimTransportSecurity
                .AcceptAsync(http, http.RequestAborted)
                .ConfigureAwait(false))
        {
            await RefuseUnavailableAsync(http)
                .ConfigureAwait(false);

            return;
        }

        if (http.User.Identities.All(identity => !identity.IsAuthenticated))
        {
            await ScimChallenge
                .AnswerAsync(http)
                .ConfigureAwait(false);

            return;
        }

        var cancellationToken = http.RequestAborted;
        var options = http.RequestServices.GetRequiredService<ScimSetTransportOptions>();
        try
        {
            var outcome = await ScimSetDeliveryOperation
                .ExecuteAsync(
                    ScimHttpOperationContext.For(http),
                    new ScimSetDeliveryRequest
                    {
                        Push = push,
                        FeedId = feedId,
                        Method = http.Request.Method,
                        ContentType = http.Request.ContentType,

                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                        // ReSharper disable once UseCollectionExpression
                        ContentLanguage = http.Request.Headers.ContentLanguage.ToArray(),
                        ReadBodyAsync = bodyCancellationToken => ScimIdentityBody.ReadContentAsync(
                            http.Request,
                            options.MaximumBytes,
                            bodyCancellationToken),
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            await WriteAsync(http, outcome, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error)
        {
            await (error.Status switch
            {
                ScimHttpStatusCodes.NotFound => RefuseUnavailableAsync(http),
                ScimHttpStatusCodes.BadRequest when push => RejectEventAsync(http, error, cancellationToken),
                _ => ScimHttpResponse.ErrorAsync(http, error.Status, error.Message, error.ScimType),
            }).ConfigureAwait(false);
        }
    }

    // WHY: A missing service, an unqualified transport and a withheld feed get the same answer, so that a caller
    // cannot tell whether the feed exists.
    private static Task RefuseUnavailableAsync(
        HttpContext http
    ) => ScimHttpResponse.ErrorAsync(http, ScimHttpStatusCodes.NotFound, "The event feed is not available.");

    // WHY: Only the rejection of a pushed event has a format of its own. RFC 8936 leaves the body of a refused poll
    // open, and both RFCs use the ordinary HTTP status for every other condition.
    // https://www.rfc-editor.org/rfc/rfc8935#section-2.3 https://www.rfc-editor.org/rfc/rfc8936#section-2.5.1
    private static async Task RejectEventAsync(
        HttpContext http,
        ScimProtocolException error,
        CancellationToken cancellationToken
    )
    {
        var code = (error as ScimSetValidationException)?.ErrorCode ?? ScimSetErrorCodes.InvalidRequest;
        http.Response.StatusCode = error.Status;
        http.Response.Headers.ContentLanguage = "en";
        http.Response.ContentType = "application/json";
        await JsonSerializer
            .SerializeAsync(
                http.Response.Body,
                new JsonObject
                {
                    [ScimSetDeliveryMembers.Error] = code,
                    [ScimSetDeliveryMembers.Description] = ScimSetErrorCodes.Describe(code),
                },
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Answers with the outcome of a push receipt or a poll.</summary>
    private static async Task WriteAsync(
        HttpContext http,
        ScimSetDeliveryOutcome outcome,
        CancellationToken cancellationToken
    )
    {
        switch (outcome)
        {
            case { Answer: ScimSetDeliveryAnswer.Method, Allow: { } allow }:
                await ScimMethodResponse
                    .WriteMethodAsync(http, allow)
                    .ConfigureAwait(false);

                break;
            case { Answer: ScimSetDeliveryAnswer.UnsupportedMediaType }:
                http.Response.Headers.Accept = outcome.Accept;
                await ScimHttpResponse
                    .ErrorAsync(
                        http,
                        ScimHttpStatusCodes.UnsupportedMediaType,
                        $"This endpoint accepts the media type {outcome.Accept}.")
                    .ConfigureAwait(false);

                break;
            case { Answer: ScimSetDeliveryAnswer.Accepted }:
                http.Response.StatusCode = StatusCodes.Status202Accepted;
                break;
            default:
                http.Response.ContentType = "application/json";
                await JsonSerializer
                    .SerializeAsync(http.Response.Body, outcome.Result, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                break;
        }
    }
}
