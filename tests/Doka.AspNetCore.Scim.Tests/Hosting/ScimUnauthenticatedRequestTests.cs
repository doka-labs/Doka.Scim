namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>
///     A caller without authentication receives 401 before the provider looks at the identifier, the body or the
///     headers of the request, so it learns nothing about them.
/// </summary>
public sealed class ScimUnauthenticatedRequestTests
{
    private const string FullUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"id":"notexistingUser",
         "userName":"bjensen","name":{"givenName":"Barbara"},"active":true}
        """;

    private const string BrokenJson = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],""";

    // WHY: Each row combines a missing credential with one more defect the provider would otherwise report, so a
    // check that ran before authentication would answer with its own status instead of 401.
    public static TheoryData<string, string, string, string?, string?, string?> Requests => new()
    {
        { "unknown id", "GET", "Users/notexistingUser", null, null, null },
        { "full body for an unknown id", "PUT", "Users/notexistingUser", FullUser, "application/scim+json", null },
        { "broken JSON", "PUT", "Users/notexistingUser", BrokenJson, "application/scim+json", null },
        {
            "invalid PATCH", "PATCH", "Users/notexistingUser", """{"Operations":"x"}""", "application/scim+json",
            null
        },
        { "unparsable precondition", "DELETE", "Users/notexistingUser", null, null, "If-Match: garbage" },
        { "unsupported content type", "POST", "Users", FullUser, "text/plain", null },
        { "unsupported accept", "POST", "Users", FullUser, "application/scim+json", "Accept: application/xml" },
        { "invalid filter", "GET", "Users?filter=userName%20eq", null, null, null },
        { "broken search body", "POST", "Users/.search", BrokenJson, "application/scim+json", null },
        { "broken root search body", "POST", ".search", BrokenJson, "application/scim+json", null },
        { "broken bulk body", "POST", "Bulk", BrokenJson, "application/scim+json", null },
        { "subject alias", "PUT", "Me", FullUser, "application/scim+json", null },
        { "unknown group", "PATCH", "Groups/notexistingGroup", BrokenJson, "application/scim+json", null },
        { "unsupported method", "PUT", "Users", FullUser, "application/scim+json", null },
        { "unknown path", "POST", "Unknown/notexisting", BrokenJson, "application/scim+json", null },
    };

    [Theory]
    [MemberData(nameof(Requests))]
    public async Task Send_NoCredentialAndAnotherDefect_Returns401ScimError(
        string defect,
        string method,
        string path,
        string? body,
        string? contentType,
        string? header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        using var request = Request(method, path, body, contentType, header);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, defect + ": " + (int)response.StatusCode);
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            "401",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.DoesNotContain("notexisting", text, StringComparison.Ordinal);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Headers.ETag);
    }

    [Fact]
    public async Task Post_NoCredentialWithAFullBody_StoresNoUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        using var request = Request("POST", "Users", FullUser, "application/scim+json", null);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        var users = await host.ReadAsync(HttpMethod.Get, "/Users", HttpStatusCode.OK, cancellationToken);
        Assert.Equal(
            0,
            users
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Post_NoCredentialWithABodyBeyondTheLimit_Returns401()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        using var request = Request("POST", "Users", new string(' ', 10_485_761), "application/scim+json", null);

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // WHY: The server cannot authenticate a request whose header section it refuses to read, so the host's header
    // limit answers first; its answer names the limit and nothing of the request.
    [Fact]
    public async Task Get_HeaderSectionBeyondTheServerLimit_Returns431WithoutRequestDetails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        using var request = Request(
            "GET",
            "Users/notexistingUser",
            null,
            null,
            "X-Padding: " + new string('a', 40_000));

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestHeaderFieldsTooLarge, response.StatusCode);
        Assert.DoesNotContain("notexisting", text, StringComparison.Ordinal);
    }

    private static HttpRequestMessage Request(
        string method,
        string path,
        string? body,
        string? contentType,
        string? header
    )
    {
        var request = new HttpRequestMessage(
            new HttpMethod(method),
            new Uri(ScimProviderTestHost.BasePath + "/" + path, UriKind.Relative));

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8);
            request.Content.Headers.ContentType =
                MediaTypeHeaderValue.Parse(Assert.IsType<string>(contentType, exactMatch: false));
        }

        if (header is not null)
        {
            var separator = header.IndexOf(':', StringComparison.Ordinal);
            request.Headers.TryAddWithoutValidation(header[..separator], header[(separator + 2)..]);
        }

        return request;
    }
}
