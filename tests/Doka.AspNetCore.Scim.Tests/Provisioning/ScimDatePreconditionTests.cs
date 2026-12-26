using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimDatePreconditionTests
{
    private const string Replacement =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"changed"}""";

    private const string Rename = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"displayName","value":"Renamed"}]}
        """;

    private const string Before = "Mon, 01 Jun 2026 11:00:00 GMT";
    private const string After = "Mon, 01 Jun 2026 13:00:00 GMT";

    private static readonly DateTimeOffset s_modified = new(
        2026,
        6,
        1,
        12,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public async Task Put_IfUnmodifiedSinceBeforeTheLastChange_Returns412WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(
            host,
            HttpMethod.Put,
            id,
            cancellationToken,
            ("If-Unmodified-Since", Before));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(version, Version(after));
    }

    [Fact]
    public async Task Put_IfUnmodifiedSinceAfterTheLastChange_AppliesTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(
            host,
            HttpMethod.Put,
            id,
            cancellationToken,
            ("If-Unmodified-Since", After));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Put_IfUnmodifiedSinceEqualToTheLastChange_AppliesTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(
            host,
            HttpMethod.Put,
            id,
            cancellationToken,
            ("If-Unmodified-Since", s_modified.ToString("R", CultureInfo.InvariantCulture)));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Put_MatchingIfMatchWithAnOlderIfUnmodifiedSince_IfMatchWinsAndAppliesTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(
            host,
            HttpMethod.Put,
            id,
            cancellationToken,
            ("If-Match", version),
            ("If-Unmodified-Since", Before));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Put_UnparsableIfUnmodifiedSince_IsIgnoredAndAppliesTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(
            host,
            HttpMethod.Put,
            id,
            cancellationToken,
            ("If-Unmodified-Since", "yesterday"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Get_IfModifiedSinceAfterTheLastChange_Returns304WithTheSameValidators()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);
        using var full = await SendAsync(host, HttpMethod.Get, id, cancellationToken);

        // Act
        using var response = await SendAsync(host, HttpMethod.Get, id, cancellationToken, ("If-Modified-Since", After));

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(full.Headers.ETag, response.Headers.ETag);
        Assert.Equal(full.Content.Headers.LastModified, response.Content.Headers.LastModified);
        Assert.Equal(full.Headers.CacheControl, response.Headers.CacheControl);
        Assert.Equal(
            full.Headers.Vary.OrderBy(value => value, StringComparer.Ordinal),
            response.Headers.Vary.OrderBy(value => value, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Get_IfModifiedSinceBeforeTheLastChange_ReturnsTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(
            host,
            HttpMethod.Get,
            id,
            cancellationToken,
            ("If-Modified-Since", Before));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Get_NonMatchingIfNoneMatchWithALaterIfModifiedSince_IfNoneMatchWinsAndReturnsTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(
            host,
            HttpMethod.Get,
            id,
            cancellationToken,
            ("If-None-Match", "\"other\""),
            ("If-Modified-Since", After));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Patch_UserWithAModificationTime_AnswersWithLastModified()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(host, HttpMethod.Patch, id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(s_modified, response.Content.Headers.LastModified);
    }

    [Fact]
    public async Task Put_UserWithAModificationTime_AnswersWithLastModified()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(host, HttpMethod.Put, id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(s_modified, response.Content.Headers.LastModified);
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    ) => ScimProviderTestHost.StartAsync(
        new ScimProviderTestPolicy { RepresentationLastModified = (_, _) => s_modified },
        cancellationToken);

    private static async Task<(string Id, string Version)> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var created = await host.CreateUserAsync("existing", cancellationToken);

        return (Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false), Version(created));
    }

    private static string Version(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("meta")
            .GetProperty("version")
            .GetString(),
        exactMatch: false);

    private static async Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        HttpMethod method,
        string id,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] headers
    )
    {
        using var request = new HttpRequestMessage(
            method,
            new Uri(ScimProviderTestHost.BasePath + "/Users/" + id, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        if (method == HttpMethod.Put
            || method == HttpMethod.Patch)
        {
            request.Content = new StringContent(
                method == HttpMethod.Put
                    ? Replacement
                    : Rename,
                Encoding.UTF8,
                "application/scim+json");
        }

        return await host.Client.SendAsync(request, cancellationToken);
    }
}
