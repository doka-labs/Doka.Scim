namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>
///     Challenges a caller through the host's default scheme and names HTTP Basic when a channel accepts it.
/// </summary>
internal static class ScimChallenge
{
    private const string BasicScheme = "Basic";

    // WHY: RFC 7617 section 2 makes the realm of a Basic challenge mandatory. The value names the protocol only,
    // because an anonymous caller must not learn channels or tenants from it; charset announces the UTF-8 decoding.
    // https://www.rfc-editor.org/rfc/rfc7617#section-2
    private const string BasicChallenge = BasicScheme + " realm=\"SCIM\", charset=\"UTF-8\"";

    /// <summary>Issues the host's challenge and adds the Basic challenge to an answer with status 401.</summary>
    /// <remarks>
    ///     WHY: RFC 7644 section 2 requires the provider to indicate every scheme it supports through
    ///     WWW-Authenticate, and the caller is still unknown, so one accepting channel is enough. The header is added
    ///     while the response starts: a host handler assigns its own challenge and may send the answer itself.
    ///     https://www.rfc-editor.org/rfc/rfc7644#section-2
    /// </remarks>
    internal static Task IssueAsync(
        HttpContext http
    )
    {
        if (ScimChannelRegistry.Of(http.RequestServices) is { AcceptsBasicAuthentication: true }
            && http
                .GetEndpoint()
                ?.Metadata
                .GetMetadata<WithoutBasic>() is null)
        {
            http.Response.OnStarting(AddBasic, http.Response);
        }

        return http.ChallengeAsync();
    }

    /// <summary>Issues the challenge and writes a SCIM error unless the host's scheme answered otherwise.</summary>
    internal static async Task AnswerAsync(
        HttpContext http
    )
    {
        await IssueAsync(http)
            .ConfigureAwait(false);

        if (http.Response is { HasStarted: false, StatusCode: ScimHttpStatusCodes.Unauthorized })
        {
            await ScimHttpResponse
                .ErrorAsync(http, ScimHttpStatusCodes.Unauthorized, "Authentication required.")
                .ConfigureAwait(false);
        }
    }

    private static Task AddBasic(
        object state
    )
    {
        var response = (HttpResponse)state;
        if (response.StatusCode == ScimHttpStatusCodes.Unauthorized
            && !NamesBasic(response.Headers.WWWAuthenticate.ToArray()))
        {
            response.Headers.Append(HeaderNames.WWWAuthenticate, BasicChallenge);
        }

        return Task.CompletedTask;
    }

    // WHY: One field line can hold several challenges whose parameters contain commas, so the framework parses it.
    private static bool NamesBasic(
        string?[] challenges
    )
    {
        using var message = new HttpResponseMessage();
        message.Headers.TryAddWithoutValidation(HeaderNames.WWWAuthenticate, challenges);

        return message.Headers.WwwAuthenticate.Any(challenge => string.Equals(
            challenge.Scheme,
            BasicScheme,
            StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Marks an endpoint that serves no SCIM channel, whose callers therefore cannot use HTTP Basic.</summary>
    internal sealed class WithoutBasic
    {
        internal static readonly WithoutBasic Instance = new();
    }
}
