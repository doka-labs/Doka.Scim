namespace Doka.AspNetCore.Scim;

internal static class ScimMethodResponse
{
    internal static readonly object DefaultCachePolicy = new();

    internal static async Task<bool> IsAuthenticatedAsync(
        HttpContext http
    )
    {
        if (!http.Response.Headers.ContainsKey(ScimHttpHeaders.CacheControl))
        {
            http.Items[DefaultCachePolicy] = true;
        }

        http.Response.Headers.CacheControl = "no-store";
        if (http.User.Identities.Any(identity => identity.IsAuthenticated))
        {
            return true;
        }

        await http
            .ChallengeAsync()
            .ConfigureAwait(false);

        if (http.Response is { HasStarted: false, StatusCode: ScimHttpStatusCodes.Unauthorized })
        {
            await ScimHttpResponse
                .ErrorAsync(http, ScimHttpStatusCodes.Unauthorized, "Authentication required.")
                .ConfigureAwait(false);
        }

        return false;
    }

    internal static async Task WriteAsync(
        HttpContext http,
        string allow
    )
    {
        if (!await IsAuthenticatedAsync(http)
            .ConfigureAwait(false))
        {
            return;
        }

        await WriteMethodAsync(http, allow)
            .ConfigureAwait(false);
    }

    internal static async Task WriteMethodAsync(
        HttpContext http,
        string allow
    )
    {
        var method = http.Request.Method;
        if (method == ScimHttpMethods.Options)
        {
            http.Response.Headers.Allow = allow;
            http.Response.StatusCode = ScimHttpStatusCodes.NoContent;
        }
        else if (method is ScimHttpMethods.Get
            or ScimHttpMethods.Head
            or ScimHttpMethods.Post
            or ScimHttpMethods.Put
            or ScimHttpMethods.Patch
            or ScimHttpMethods.Delete
            or ScimHttpMethods.Connect
            or ScimHttpMethods.Trace)
        {
            http.Response.Headers.Allow = allow;
            await ScimHttpResponse
                .ErrorAsync(http, ScimHttpStatusCodes.MethodNotAllowed, "Method not allowed.")
                .ConfigureAwait(false);
        }
        else
        {
            await ScimHttpResponse
                .ErrorAsync(http, ScimHttpStatusCodes.NotImplemented, "Unknown method.")
                .ConfigureAwait(false);
        }
    }
}
