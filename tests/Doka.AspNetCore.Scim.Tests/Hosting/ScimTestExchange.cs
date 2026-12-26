namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Sends requests whose representation headers reach the provider exactly as a test writes them.</summary>
internal static class ScimTestExchange
{
    internal const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    internal const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";
    internal const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    internal const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    internal const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";

    /// <summary>A null content type omits the header; an empty one sends the header without a value.</summary>
    internal static async Task<HttpResponseMessage> ExchangeAsync(
        this ScimProviderTestHost host,
        HttpMethod method,
        string path,
        CancellationToken cancellationToken,
        string? body = null,
        string? contentType = "application/scim+json",
        string? accept = null,
        string? ifMatch = null,
        bool authenticated = true
    )
    {
        using var request = new HttpRequestMessage(
            method,
            new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative));

        if (authenticated)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        }

        if (accept is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept", accept);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (body is not null)
        {
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            if (contentType is not null)
            {
                request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            }
        }

        return await host.Client.SendAsync(request, cancellationToken);
    }

    internal static async Task<JsonElement> ReadJsonAsync(
        this HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        return document.RootElement.Clone();
    }

    /// <summary>Checks the complete error contract; a null SCIM type requires the member to be absent.</summary>
    internal static void AssertError(
        JsonElement error,
        string status,
        string? scimType,
        string detail
    )
    {
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            status,
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            detail,
            error
                .GetProperty("detail")
                .GetString());

        Assert.Equal(
            scimType,
            error.TryGetProperty("scimType", out var type)
                ? type.GetString()
                : null);
    }

    /// <summary>Checks that the detail of a 500 names the failure, the next step and a correlation ID.</summary>
    internal static void AssertFailureDetail(
        string failure,
        string? detail
    ) => Assert.Matches(
        "^"
        + Regex.Escape(failure)
        + @" (Repeat the request|The outcome may be unknown: read the resource before repeating the request)\."
        + " If the failure persists, give the service provider the correlation ID [0-9a-f]{8}(-[0-9a-f]{4}){3}"
        + @"-[0-9a-f]{12}\.$",
        detail);

    extension(
        JsonElement resource
    )
    {
        internal string Id() => Assert.IsType<string>(
            resource
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        internal string Version() => Assert.IsType<string>(
            resource
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            exactMatch: false);
    }
}
