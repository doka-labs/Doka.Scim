using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimRequiredPreconditionTests
{
    private const string Replacement =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"changed"}""";

    private const string Patch = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"userName","value":"changed"}]}""";

    [Theory]
    [InlineData("PUT", null)]
    [InlineData("PATCH", null)]
    [InlineData("DELETE", null)]
    [InlineData("PUT", "*")]
    [InlineData("PATCH", "*")]
    [InlineData("DELETE", "*")]
    public async Task Write_HostRequiresAVersionWithoutOne_Returns428NoStoreWithoutEffect(
        string method,
        string? ifMatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RequireIfMatch = true },
            cancellationToken);

        var created = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        // Act
        using var response = await SendAsync(host, method, id, ifMatch, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            "428",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "existing",
            after
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            created
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            after
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [InlineData("PUT", HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData("PATCH", HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData("DELETE", HttpStatusCode.NoContent, HttpStatusCode.NotFound)]
    public async Task Write_HostRequiresAVersionWithTheCurrentOne_AppliesTheChange(
        string method,
        HttpStatusCode expected,
        HttpStatusCode afterwards
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RequireIfMatch = true },
            cancellationToken);

        var created = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var version = Assert.IsType<string>(
            created
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            exactMatch: false);

        // Act
        using var response = await SendAsync(host, method, id, version, cancellationToken);
        using var after = await host.SendAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(afterwards, after.StatusCode);
    }

    [Theory]
    [InlineData("PUT", HttpStatusCode.OK)]
    [InlineData("PATCH", HttpStatusCode.OK)]
    [InlineData("DELETE", HttpStatusCode.NoContent)]
    public async Task Write_HostDoesNotRequireAVersion_AppliesTheChangeWithoutOne(
        string method,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        // Act
        using var response = await SendAsync(host, method, id, null, cancellationToken);

        // Assert
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("PUT", "If-Match", "unquoted")]
    [InlineData("PATCH", "If-Match", "w/\"a\"")]
    [InlineData("DELETE", "If-Match", "\"a\",*")]
    [InlineData("GET", "If-None-Match", "unquoted")]
    [InlineData("PUT", "If-None-Match", "\"a")]
    public async Task Send_MalformedEntityTagCondition_Returns400WithoutScimTypeOrEffect(
        string method,
        string header,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        // Act
        using var response = await SendAsync(host, method, id, null, cancellationToken, (header, value));
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            "400",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "Invalid entity tag condition.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.Equal(
            created
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            after
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Theory]
    [InlineData("PUT", true)]
    [InlineData("PATCH", true)]
    [InlineData("DELETE", true)]
    [InlineData("PUT", false)]
    [InlineData("PATCH", false)]
    [InlineData("DELETE", false)]
    public async Task Write_StaleVersion_Returns412WithoutEffectWhetherOrNotTheHostRequiresOne(
        string method,
        bool requireIfMatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RequireIfMatch = requireIfMatch },
            cancellationToken);

        var created = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        // Act
        using var response = await SendAsync(host, method, id, "W/\"stale\"", cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(
            "412",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "A request precondition was not met.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));

        Assert.Equal(
            created
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            after
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Fact]
    public async Task Put_WithoutIfMatchByDefault_OverwritesAChangeTheClientHasNotRead()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var read = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            read
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var staleVersion = Assert.IsType<string>(
            read
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            exactMatch: false);

        await host.ReadAsync(
            HttpMethod.Put,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:"""
            + """User"],"userName":"existing","displayName":"intermediate"}""");

        // Act
        using var guarded = await SendAsync(host, "PUT", id, staleVersion, cancellationToken);
        var (afterGuardedStatus, afterGuarded) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/" + id,
            cancellationToken);

        using var unguarded = await SendAsync(host, "PUT", id, null, cancellationToken);
        var (afterUnguardedStatus, afterUnguarded) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/" + id,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterGuardedStatus);
        Assert.Equal(HttpStatusCode.OK, afterUnguardedStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, guarded.StatusCode);
        Assert.Equal(
            "intermediate",
            afterGuarded
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(HttpStatusCode.OK, unguarded.StatusCode);
        Assert.False(afterUnguarded.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task Put_IfMatchSplitOverTwoFieldLines_MatchesATagFromEitherLine()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var version = Assert.IsType<string>(
            created
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            exactMatch: false);

        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            new Uri(ScimProviderTestHost.BasePath + "/Users/" + id, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation("If-Match", "\"other\"");
        request.Headers.TryAddWithoutValidation("If-Match", version);
        request.Content = new StringContent(Replacement, Encoding.UTF8, "application/scim+json");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("If-Match", "\"x\"")]
    [InlineData("If-None-Match", "*")]
    [InlineData("If-Unmodified-Since", "Thu, 01 Jan 1970 00:00:00 GMT")]
    public async Task PostBulk_OuterPrecondition_IsIgnoredAndEveryOperationRuns(
        string header,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy { RequireIfMatch = true },
            cancellationToken);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(ScimProviderTestHost.BasePath + "/Bulk", UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation(header, value);
        request.Content = new StringContent(
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST",
            "path":"/Users","bulkId":"one","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
            "userName":"bulk-user"}}]}
            """,
            Encoding.UTF8,
            "application/scim+json");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var (usersStatus, users) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22bulk-user%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "201",
            reply
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            1,
            users
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task PostBulk_MatchingOuterIfMatch_DoesNotReplaceAStaleOperationVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var version = Assert.IsType<string>(
            created
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            exactMatch: false);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(ScimProviderTestHost.BasePath + "/Bulk", UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation("If-Match", version);
        request.Content = new StringContent(
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"PUT",
            "path":"/Users/{{{id}}}","version":"W/\"stale\"",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"changed"}}]}
            """,
            Encoding.UTF8,
            "application/scim+json");

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "412",
            reply
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "existing",
            after
                .GetProperty("userName")
                .GetString());
    }

    private static async Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string method,
        string id,
        string? ifMatch,
        CancellationToken cancellationToken,
        (string Name, string Value)? extra = null
    )
    {
        using var request = new HttpRequestMessage(
            new HttpMethod(method),
            new Uri(ScimProviderTestHost.BasePath + "/Users/" + id, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (extra is { } header)
        {
            request.Headers.TryAddWithoutValidation(header.Name, header.Value);
        }

        var body = method switch
        {
            "PUT" => Replacement,
            "PATCH" => Patch,
            _ => null,
        };

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        }

        return await host.Client.SendAsync(request, cancellationToken);
    }
}
