namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimCursorPaginationTests
{
    [Fact]
    public async Task GetUsers_HostChoosesIndexAsDefault_ServesARequestWithoutPaginationParameterByIndex()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new ScimSearchOptions { DefaultMethod = ScimPaginationMethod.Offset },
            cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?count=1&sortBy=userName",
            cancellationToken);

        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(["alice"], UserNames(page));
        Assert.Equal(1, Integer(page, "startIndex"));
        Assert.False(page.TryGetProperty("nextCursor", out _));
        var pagination = configuration.GetProperty("pagination");
        Assert.Equal("index", Text(pagination, "defaultPaginationMethod"));
        Assert.True(
            pagination
                .GetProperty("cursor")
                .GetBoolean());
    }

    [Fact]
    public async Task GetUsers_HostChoosesIndexAsDefault_StillServesAnExplicitCursorRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new ScimSearchOptions { DefaultMethod = ScimPaginationMethod.Offset },
            cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?cursor=&count=1&sortBy=userName",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(["alice"], UserNames(page));
        Assert.True(page.TryGetProperty("nextCursor", out _));
        Assert.False(page.TryGetProperty("startIndex", out _));
    }

    [Fact]
    public async Task GetUsers_DefaultMethodLeftUnset_ServesARequestWithoutPaginationParameterByCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?count=1&sortBy=userName",
            cancellationToken);

        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(["alice"], UserNames(page));
        Assert.True(page.TryGetProperty("nextCursor", out _));
        Assert.False(page.TryGetProperty("startIndex", out _));
        Assert.Equal("cursor", Text(configuration.GetProperty("pagination"), "defaultPaginationMethod"));
    }
}
