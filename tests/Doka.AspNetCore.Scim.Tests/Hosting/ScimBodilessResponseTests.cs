namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimBodilessResponseTests
{
    private const string Change = $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
        + $$"""{"op":"replace","path":"displayName","value":"Changed"}]}""";

    [Theory]
    [InlineData(null)]
    [InlineData("application/json")]
    [InlineData("application/scim+json")]
    public async Task DeleteUser_Existing_Returns204WithoutContentType(
        string? accept
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("leaving", cancellationToken)).Id();

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Delete, path, cancellationToken, accept: accept);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(response.Content.Headers.Contains("Content-Type"));
        Assert.Empty(content);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/json")]
    [InlineData("application/scim+json")]
    public async Task PatchUser_HostPreferringNoContent_Returns204WithoutContentType(
        string? accept
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { PreferNoContentForPatch = true };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("changing", cancellationToken)).Id();

        // Act
        using var response = await host.ExchangeAsync(
            HttpMethod.Patch,
            path,
            cancellationToken,
            Change,
            accept: accept);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(response.Content.Headers.Contains("Content-Type"));
        Assert.Empty(content);
    }

    [Theory]
    [InlineData("/Users", null)]
    [InlineData("/Users", "application/json")]
    [InlineData("/Users/{id}", null)]
    [InlineData("/Users/{id}", "application/json")]
    [InlineData("/Users/.search", null)]
    [InlineData("/Groups", null)]
    [InlineData("/.search", null)]
    [InlineData("/Bulk", "application/json")]
    [InlineData("/Me", null)]
    [InlineData("/ServiceProviderConfig", "application/json")]
    [InlineData("/Schemas", null)]
    [InlineData("/ResourceTypes", null)]
    public async Task Options_MappedRoute_Returns204WithoutContentType(
        string target,
        string? accept
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = target.Replace(
            "{id}",
            (await host.CreateUserAsync("existing", cancellationToken)).Id(),
            StringComparison.Ordinal);

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Options, path, cancellationToken, accept: accept);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(response.Content.Headers.Contains("Content-Type"));
        Assert.NotEmpty(response.Content.Headers.Allow);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData("", "GET,HEAD,OPTIONS")]
    [InlineData("/.search", "OPTIONS,POST")]
    public async Task Options_RootSearch_ReturnsExactlyTheSearchMethods(
        string target,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Options, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(expected, AllowOf(response));
    }

    [Theory]
    [InlineData("", "POST", "GET,HEAD,OPTIONS")]
    [InlineData("", "PUT", "GET,HEAD,OPTIONS")]
    [InlineData("", "PATCH", "GET,HEAD,OPTIONS")]
    [InlineData("", "DELETE", "GET,HEAD,OPTIONS")]
    [InlineData("/.search", "GET", "OPTIONS,POST")]
    [InlineData("/.search", "PUT", "OPTIONS,POST")]
    [InlineData("/.search", "PATCH", "OPTIONS,POST")]
    [InlineData("/.search", "DELETE", "OPTIONS,POST")]
    public async Task RootSearch_UnsupportedMethod_Returns405WithTheSearchMethods(
        string target,
        string method,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(new HttpMethod(method), target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(expected, AllowOf(response));
    }

    [Fact]
    public async Task HeadUser_Existing_ReturnsTheHeadersOfGetWithoutABody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("existing", cancellationToken)).Id();
        using var get = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);

        // Act
        using var head = await host.ExchangeAsync(HttpMethod.Head, path, cancellationToken);
        var content = await head.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(get.Content.Headers.ContentType, head.Content.Headers.ContentType);
        Assert.Equal(get.Content.Headers.ContentLength, head.Content.Headers.ContentLength);
        Assert.Equal(get.Headers.ETag, head.Headers.ETag);
        Assert.Empty(content);
    }

    [Fact]
    public async Task PatchUser_HostWithoutNoContentPreference_Returns200WithTheNegotiatedContentType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("changing", cancellationToken)).Id();

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Patch, path, cancellationToken, Change);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/scim+json", response.Content.Headers.ContentType?.ToString());
        Assert.NotEmpty(content);
    }

    private static string AllowOf(
        HttpResponseMessage response
    ) => string.Join(",", response.Content.Headers.Allow.Order(StringComparer.Ordinal));
}
