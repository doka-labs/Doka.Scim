namespace Doka.AspNetCore.Scim;

internal static class ScimMethodResponse
{
    internal static readonly object DefaultCachePolicy = new();

    /// <summary>
    ///     Forbids caching and answers an anonymous caller with the challenge; returns whether the caller is
    ///     authenticated and the request goes on.
    /// </summary>
    internal static async Task<bool> ChallengeUnlessAuthenticatedAsync(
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

        await ScimChallenge
            .AnswerAsync(http)
            .ConfigureAwait(false);

        return false;
    }

    internal static async Task WriteAsync(
        HttpContext http,
        string allow
    )
    {
        if (!await ChallengeUnlessAuthenticatedAsync(http)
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
        else if (ScimHttpMethods.IsRecognized(method))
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
