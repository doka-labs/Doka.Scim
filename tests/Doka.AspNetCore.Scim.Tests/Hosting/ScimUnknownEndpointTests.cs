namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimUnknownEndpointTests
{
    public static TheoryData<string, string> UnknownTargets() => new()
    {
        { "GET", "/Unknown" },
        { "GET", "/Users/2819c223/photos/extra" },
        { "GET", "/v2/Unknown" },
        { "GET", "/version1/Users" },
        { "POST", "/Unknown" },
        { "PUT", "/Unknown/1" },
        { "PATCH", "/Unknown/1" },
        { "DELETE", "/Unknown/1" },
    };

    [Theory]
    [MemberData(nameof(UnknownTargets))]
    public async Task Send_UnknownPathBelowMappedProvider_Returns404WithScimError(
        string method,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(new HttpMethod(method), path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var error = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "404",
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
    }

    [Fact]
    public async Task Get_UserWithAndWithoutTheVersionSegment_ReturnsTheSameUserAsVersion2()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = (await host.CreateUserAsync("versioned", cancellationToken))
            .GetProperty("id")
            .GetString();

        // Act
        using var plain = await host.SendAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        using var versioned = await host.SendAsync(HttpMethod.Get, "/v2/Users/" + id, cancellationToken);
        var plainUser = await ReadJsonAsync(plain, cancellationToken);
        var versionedUser = await ReadJsonAsync(versioned, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal(HttpStatusCode.OK, versioned.StatusCode);
        Assert.Equal(plainUser.GetRawText(), versionedUser.GetRawText());
        Assert.Equal(
            "versioned",
            versionedUser
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task PostAndGet_CollectionNamedLikeTheVersionAlias_IsServedByThatCollection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = new ScimResourceTypeDefinition("Staff", "/Staff", ScimIdentitySchemas.User);
        var legacy = new ScimResourceTypeDefinition("LegacyStaff", "/v2/Staff", ScimIdentitySchemas.User);
        var policy = new ScimProviderTestPolicy { MountedTypes = [staff, legacy] };
        policy.ProvisionedTypes.UnionWith([staff.Name, legacy.Name]);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var created = await host.ReadAsync(
            HttpMethod.Post,
            "/v2/Staff",
            HttpStatusCode.Created,
            cancellationToken,
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"legacy"}""");

        var plain = await host.ReadAsync(HttpMethod.Get, "/Staff", HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            "LegacyStaff",
            created
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(
            0,
            plain
                .GetProperty("totalResults")
                .GetInt32());
    }

    public static TheoryData<string, string> UnsupportedVersions() => new()
    {
        { "GET", "/v1/Users" },
        { "GET", "/v3/Groups/1" },
        { "POST", "/v1/Users" },
        { "PUT", "/v20/Users/1" },
        { "PATCH", "/v1/Users/1" },
        { "DELETE", "/v0/Users/1" },
        { "GET", "/v1" },
    };

    [Theory]
    [MemberData(nameof(UnsupportedVersions))]
    public async Task Send_UnsupportedVersionSegment_Returns400InvalidVers(
        string method,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(new HttpMethod(method), path, cancellationToken);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(
            error,
            "400",
            "invalidVers",
            "The specified SCIM protocol version is not supported.");
    }

    [Fact]
    public async Task Get_UnknownPathWithoutCredentials_Returns401LikeAnUnknownResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        using var unknownResource = await host.SendAsync(
            HttpMethod.Get,
            "/Users/missing",
            cancellationToken,
            authenticated: false);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Unknown", cancellationToken, authenticated: false);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, unknownResource.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var error = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(
            "401",
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(await unknownResource.Content.ReadAsStringAsync(cancellationToken), error.GetRawText());
    }

    [Fact]
    public async Task Get_UnsupportedVersionSegmentWithoutCredentials_Returns401BeforeTheVersionCheck()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/v1/Users", cancellationToken, authenticated: false);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var error = await ReadJsonAsync(response, cancellationToken);
        Assert.False(error.TryGetProperty("scimType", out _));
    }

    [Fact]
    public async Task Get_UnknownPath_AnswersWithTheBodyOfAnUnknownResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var unknownResource = await host.ReadAsync(
            HttpMethod.Get,
            "/Users/missing",
            HttpStatusCode.NotFound,
            cancellationToken);

        // Act
        var (unknownPathStatus, unknownPath) = await host.AnswerAsync(HttpMethod.Get, "/Unknown", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, unknownPathStatus);
        Assert.Equal(unknownResource.GetRawText(), unknownPath.GetRawText());
    }

    [Fact]
    public async Task Head_UnknownPath_Returns404WithTheErrorMediaType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Head, "/Unknown", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/Users")]
    [InlineData("/ServiceProviderConfig")]
    [InlineData("/Unknown")]
    public async Task Head_PathWhoseGetHasABody_ReportsItsLengthAndWritesNoBody(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var written = new ScimWrittenBody();
        var policy = new ScimProviderTestPolicy { EndpointConvention = written.Capture };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        using var get = await host.SendAsync(HttpMethod.Get, path, cancellationToken);
        var getBytes = written.Bytes;

        // Act
        using var head = await host.SendAsync(HttpMethod.Head, path, cancellationToken);

        // Assert
        Assert.True(getBytes > 0, "The GET wrote no body.");
        Assert.Equal(get.StatusCode, head.StatusCode);
        Assert.Equal(getBytes, head.Content.Headers.ContentLength);
        Assert.Equal(getBytes, written.Bytes);
    }

    [Fact]
    public async Task Put_BulkEndpoint_KeepsScimMethodNotAllowedWithAllow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Put, "/Bulk", cancellationToken, "{}");

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["POST", "OPTIONS"], response.Content.Headers.Allow);
        var error = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(
            "405",
            error
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task Get_RouteInTheGroupRestrictedToPost_KeepsFrameworkMethodNotAllowed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy(),
            cancellationToken,
            group => group.MapPost("/host-actions/{id}", (string id) => Results.Text(id)));

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/host-actions/7", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["POST"], response.Content.Headers.Allow);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Fact]
    public async Task Get_PathViolatesConstraintOfRouteRestrictedToPost_Returns404WithScimError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy(),
            cancellationToken,
            group => group.MapPost("/host-actions/{id:int}", (int id) => Results.Json(id)));

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/host-actions/seven", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await ReadJsonAsync(response, cancellationToken);
        Assert.Equal(
            "404",
            error
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task Post_RouteInTheGroupRestrictedToPost_ReachesTheHostRoute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy(),
            cancellationToken,
            group => group.MapPost("/host-actions/{id}", (string id) => Results.Text(id)));

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/host-actions/7", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("7", await response.Content.ReadAsStringAsync(cancellationToken));
    }

    [Fact]
    public async Task Get_HostCatchAllRouteInTheGroup_ReachesTheHostRoute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy(),
            cancellationToken,
            group => group.Map("/{**rest}", (string rest) => Results.Text("host:" + rest)));

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Unknown/deep", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("host:Unknown/deep", await response.Content.ReadAsStringAsync(cancellationToken));
    }

    [Fact]
    public async Task Get_HostFallbackInTheGroup_ReachesTheHostFallback()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy(),
            cancellationToken,
            group => group.MapFallback(() => Results.Text("host fallback")));

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/Unknown/deep", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("host fallback", await response.Content.ReadAsStringAsync(cancellationToken));
    }

    [Fact]
    public async Task Get_PathOutsideTheMappedGroup_KeepsTheHostNotFoundAnswer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "/../../other/Unknown", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    private static async Task<JsonElement> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement.Clone();
    }
}
