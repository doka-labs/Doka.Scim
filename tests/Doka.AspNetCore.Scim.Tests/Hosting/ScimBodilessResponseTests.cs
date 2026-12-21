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
}
