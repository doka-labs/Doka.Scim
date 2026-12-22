namespace Doka.AspNetCore.Scim;

public static partial class ScimDiscoveryEndpointExtensions
{
    private const string HelpMediaType = "text/html; charset=utf-8";

    // WHY: The option instance is read through a scope because a host may register it with a scoped lifetime,
    // which the root provider refuses to resolve.
    private static bool HelpEnabled(
        IServiceProvider services
    )
    {
        using var scope = services.CreateScope();

        return scope.ServiceProvider.GetService<ScimHelpOptions>() is not { Enabled: false };
    }

    private static async Task HandleHelpAsync(
        HttpContext http,
        bool allowAnonymousSchemas,
        bool allowAnonymousResourceTypes
    )
    {
        http.Response.Headers.CacheControl = "no-store";
        try
        {
            var authenticated = http.User.Identities.Any(identity => identity.IsAuthenticated);
            var request = new ScimHelpRequest
            {
                Method = http.Request.Method,
                Admission = ScimAdmission.For(http),
                Conditions = ScimRequestConditions.Fields(http.Request.Headers),
                Channel = Channel(http, true),
                ReadsSchemas = authenticated || allowAnonymousSchemas,
                ReadsResourceTypes = authenticated || allowAnonymousResourceTypes,
            };

            var outcome = await ScimHelpOperation
                .ExecuteAsync(ScimHttpOperationContext.For(http), request, http.RequestAborted)
                .ConfigureAwait(false);

            await WriteHelpAsync(http, outcome)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (!http.Response.HasStarted)
        {
            await ScimHttpResponse
                .ErrorAsync(http, error.Status, error.Message, error.ScimType)
                .ConfigureAwait(false);
        }
    }

    private static async Task WriteHelpAsync(
        HttpContext http,
        ScimHelpOutcome outcome
    )
    {
        switch (outcome)
        {
            case { Answer: ScimDiscoveryAnswer.Methods, Allow: { } allow }:
                await ScimMethodResponse
                    .WriteMethodAsync(http, allow)
                    .ConfigureAwait(false);

                return;
            case { Answer: ScimDiscoveryAnswer.NotModified }:
                http.Response.StatusCode = StatusCodes.Status304NotModified;

                return;
        }

        var content = Encoding.UTF8.GetBytes(outcome.Page ?? string.Empty);

        // WHY: The page shows text from the host and from schema descriptions. It needs no script, style or frame,
        // so the browser is told to run none and not to guess another media type.
        http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.ContentType = HelpMediaType;
        http.Response.ContentLength = content.Length;
        if (http.Request.Method == ScimHttpMethods.Head)
        {
            await http
                .Response
                .StartAsync(http.RequestAborted)
                .ConfigureAwait(false);

            return;
        }

        await http
            .Response
            .Body
            .WriteAsync(content, http.RequestAborted)
            .ConfigureAwait(false);
    }

    /// <summary>Marks the help route, whose path lies one segment below the discovery routes.</summary>
    private sealed class ScimHelpRoute
    {
        internal static readonly ScimHelpRoute Instance = new();
    }
}
