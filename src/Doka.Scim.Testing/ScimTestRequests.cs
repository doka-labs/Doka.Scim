namespace Doka.Scim.Testing;

/// <summary>
///     Creates synthetic schema-correct requests and checks HTTP outcomes without requiring a test framework.
/// </summary>
[PublicAPI]
public static class ScimTestRequests
{
    /// <summary>Creates a separate SCIM User document with an isolated user name unless one is specified.</summary>
    public static JsonObject User(
        string? userName = null
    ) => new()
    {
        [ScimAttributeNames.Schemas] = new JsonArray(ScimIdentitySchemas.User.Id),
        [ScimAttributeNames.UserName] = userName
            ?? "scim-test-"
            + Guid
                .NewGuid()
                .ToString("N"),
    };

    /// <summary>Creates a request using SCIM media types. The caller owns the returned message.</summary>
    public static HttpRequestMessage Create(
        HttpMethod method,
        Uri uri,
        JsonObject? document = null
    )
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(uri);
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Accept.ParseAdd("application/scim+json");
        if (document is not null)
        {
            request.Content = JsonContent.Create(
                document,
                mediaType: new MediaTypeHeaderValue("application/scim+json"));
        }

        return request;
    }

    /// <summary>
    ///     Returns the JSON body after checking the expected status. A mismatch omits any response payload from
    ///     diagnostics.
    /// </summary>
    public static async Task<JsonElement> ReadAsync(
        HttpResponseMessage response,
        HttpStatusCode expected,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.StatusCode != expected)
        {
            throw new InvalidOperationException(
                FormattableString.Invariant(
                    $"Expected SCIM HTTP {(int)expected}, received {(int)response.StatusCode}."));
        }

        return await response
            .Content
            .ReadFromJsonAsync<JsonElement>(cancellationToken)
            .ConfigureAwait(false);
    }
}
