using BadHttpRequestException = Microsoft.AspNetCore.Http.BadHttpRequestException;

namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Wraps every SCIM endpoint so that transport and unexpected failures end in an error body.</summary>
internal static partial class ScimEndpointGuard
{
    private const string FailureDetail = "The request could not be completed.";
    private const string CredentialsDetail = "The presented credentials are not accepted.";
    private const string SlowBodyDetail = "The request body arrived slower than the minimum data rate.";

    // WHY: RFC 7644 section 7.2 says service providers MUST require transport-layer security, so every SCIM
    // endpoint checks the transport itself; a host behind a TLS terminator confirms it through its
    // IScimProxyTransportAuthority.
    // https://www.rfc-editor.org/rfc/rfc7644#section-7.2
    internal static RequestDelegate Wrap(
        RequestDelegate next,
        bool checkTransport
    ) => checkTransport
        ? http => RunSecuredAsync(http, next)
        : http => RunAsync(http, next);

    private static async Task RunSecuredAsync(
        HttpContext http,
        RequestDelegate next
    )
    {
        if (!await ScimTransportSecurity
            .AcceptAsync(http, http.RequestAborted)
            .ConfigureAwait(false))
        {
            await ScimTransportSecurity
                .RejectAsync(http)
                .ConfigureAwait(false);

            return;
        }

        await RunAsync(http, next)
            .ConfigureAwait(false);
    }

    private static async Task RunAsync(
        HttpContext http,
        RequestDelegate next
    )
    {
        try
        {
            if (!ScimCallerCredentials.Accept(http))
            {
                await RefuseCredentialsAsync(http)
                    .ConfigureAwait(false);

                return;
            }

            await next(http)
                .ConfigureAwait(false);
        }
        catch (BadHttpRequestException error) when (!http.Response.HasStarted
            && error.StatusCode == ScimHttpStatusCodes.RequestTimeout)
        {
            // WHY: Kestrel ends a body below the minimum data rate with a 408 that it would send without a body,
            // while RFC 7644 section 3.12 requires a SCIM error body on every error response.
            // https://www.rfc-editor.org/rfc/rfc7644#section-3.12
            http.Response.Clear();
            http.Response.Headers.CacheControl = "no-store";
            ScimSubjectLocation.Restore(http);
            await ScimHttpResponse
                .ErrorAsync(http, ScimHttpStatusCodes.RequestTimeout, SlowBodyDetail)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (!http.Response.HasStarted
            && error is not BadHttpRequestException
            && !(error is OperationCanceledException && http.RequestAborted.IsCancellationRequested))
        {
            // WHY: RFC 7644 section 3.12 requires every error to carry a SCIM error body. The detail stays generic,
            // because the message of a host or framework exception can carry request data or internals. A
            // BadHttpRequestException is the server's own rejection of the connection's framing, such as an
            // oversized trailer, whose status the server sets itself.
            // https://www.rfc-editor.org/rfc/rfc7644#section-3.12
            Failed(
                http
                    .RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(ScimEndpointGuard)),
                error.GetType()
                    .FullName,
                ScimRequestCorrelation.For(http)
                    .Id,
                error);

            http.Response.Clear();
            http.Response.Headers.CacheControl = "no-store";
            ScimSubjectLocation.Restore(http);
            await ScimHttpResponse
                .WriteErrorAsync(
                    http,
                    ScimHttpStatusCodes.InternalServerError,
                    ScimFailureAdvice.Describe(http, FailureDetail))
                .ConfigureAwait(false);
        }
    }

    private static async Task RefuseCredentialsAsync(
        HttpContext http
    )
    {
        http.Response.Headers.CacheControl = "no-store";
        await ScimChallenge
            .IssueAsync(http)
            .ConfigureAwait(false);

        if (!http.Response.HasStarted)
        {
            await ScimHttpResponse
                .ErrorAsync(http, ScimHttpStatusCodes.Unauthorized, CredentialsDetail)
                .ConfigureAwait(false);
        }
    }

    [LoggerMessage(
        EventId = 1601,
        EventName = "ScimUnhandledFailure",
        Level = LogLevel.Error,
        Message = "A SCIM request failed with an unhandled {ExceptionType} under correlation {CorrelationId}.")]
    private static partial void Failed(
        ILogger logger,
        string? exceptionType,
        Guid correlationId,
        Exception error
    );

    /// <summary>Marks an endpoint that refuses an unqualified transport itself, before any other check.</summary>
    internal sealed class OwnTransportCheck
    {
        internal static readonly OwnTransportCheck Instance = new();
    }
}
