using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>Sends the same search as GET query or POST body and reads the pages of the provider host.</summary>
internal static class ScimCursorRequests
{
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";

    private static readonly ScimAuthenticationScheme s_bearer = new("oauthbearertoken", "Bearer", "Test bearer token.");

    internal static ScimServiceCapabilities Capabilities { get; } = new([s_bearer]);

    internal static async Task<ScimProviderTestHost> StartAsync(
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken,
        params string[] users
    )
    {
        var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        foreach (var user in users)
        {
            await host.CreateUserAsync(user, cancellationToken);
        }

        return host;
    }

    /// <summary>Sends the parameters as query members of a GET or as members of a SearchRequest.</summary>
    internal static Task<(HttpStatusCode Status, JsonElement Body)> SearchAsync(
        ScimProviderTestHost host,
        bool post,
        JsonObject parameters,
        CancellationToken cancellationToken,
        string path = "/Users"
    )
    {
        if (!post)
        {
            var query = string.Join(
                "&",
                parameters.Select(item => item.Key + "=" + Uri.EscapeDataString(item.Value?.ToString() ?? "")));

            return host.AnswerAsync(HttpMethod.Get, path + "?" + query, cancellationToken);
        }

        var body = parameters
            .DeepClone()
            .AsObject();

        body["schemas"] = new JsonArray(SearchSchema);

        return host.AnswerAsync(HttpMethod.Post, path + "/.search", cancellationToken, body.ToJsonString());
    }

    /// <summary>Sends a search that the arrangement of a case needs to succeed.</summary>
    internal static async Task<JsonElement> PageAsync(
        ScimProviderTestHost host,
        bool post,
        JsonObject parameters,
        CancellationToken cancellationToken,
        string path = "/Users"
    )
    {
        var (status, body) = await SearchAsync(host, post, parameters, cancellationToken, path);

        return status == HttpStatusCode.OK
            ? body
            : throw new InvalidOperationException("The arranged search failed: " + body);
    }

    /// <summary>Copies the parameters with the given cursor.</summary>
    internal static JsonObject With(
        JsonObject parameters,
        string? cursor
    )
    {
        var next = parameters
            .DeepClone()
            .AsObject();

        next["cursor"] = cursor;

        return next;
    }

    internal static JsonObject Json(
        string parameters
    ) => JsonNode
            .Parse(parameters)
            ?.AsObject()
        ?? throw new ArgumentException("The search parameters are empty.", nameof(parameters));

    internal static string? Text(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;

    internal static string Next(
        JsonElement page
    ) => Text(page, "nextCursor") ?? throw new InvalidOperationException("The page has no nextCursor: " + page);

    internal static string Previous(
        JsonElement page
    ) => Text(page, "previousCursor") ?? throw new InvalidOperationException("The page has no previousCursor: " + page);

    internal static int? Total(
        JsonElement page
    ) => page.TryGetProperty("totalResults", out var total)
        ? total.GetInt32()
        : null;

    internal static string?[] Values(
        JsonElement page,
        string attribute = "userName"
    ) => page.TryGetProperty("Resources", out var resources)
        ? resources
            .EnumerateArray()
            .Select(resource => Text(resource, attribute))
            .ToArray()
        : [];

    /// <summary>Asserts one complete SCIM error without any member of a list response.</summary>
    internal static void AssertError(
        (HttpStatusCode Status, JsonElement Body) answer,
        HttpStatusCode status,
        string? scimType
    )
    {
        Assert.Equal(status, answer.Status);
        Assert.Equal(
            [ScimProviderTestHost.ErrorSchema],
            answer
                .Body
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(schema => schema.GetString())
                .ToArray());

        Assert.Equal(((int)status).ToString(CultureInfo.InvariantCulture), Text(answer.Body, "status"));
        Assert.Equal(scimType, Text(answer.Body, "scimType"));
        foreach (var member in new[] { "Resources", "totalResults", "nextCursor", "previousCursor" })
        {
            Assert.False(answer.Body.TryGetProperty(member, out _));
        }
    }
}
