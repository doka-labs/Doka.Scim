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
        Assert.Equal(1, Integer(page, "startIndex"));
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
        Assert.Equal(1, Integer(page, "startIndex"));
        Assert.Equal("cursor", Text(configuration.GetProperty("pagination"), "defaultPaginationMethod"));
    }

    [Fact]
    public async Task GetUsers_CursorWalkInBothDirections_ReportsTheIndexOfTheFirstResultOnEveryPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(null, cancellationToken);
        const string query = "/Users?count=1&sortBy=userName";
        var first = await host.ReadAsync(HttpMethod.Get, query, HttpStatusCode.OK, cancellationToken);
        var second = await host.ReadAsync(
            HttpMethod.Get,
            query + "&cursor=" + Text(first, "nextCursor"),
            HttpStatusCode.OK,
            cancellationToken);

        // Act
        var third = await host.ReadAsync(
            HttpMethod.Get,
            query + "&cursor=" + Text(second, "nextCursor"),
            HttpStatusCode.OK,
            cancellationToken);

        var back = await host.ReadAsync(
            HttpMethod.Get,
            query + "&cursor=" + Text(third, "previousCursor"),
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal(["carol"], UserNames(third));
        Assert.Equal(["bob"], UserNames(back));
        Assert.Equal(
            [1, 2, 3, 2],
            new[] { first, second, third, back }
                .Select(page => Integer(page, "startIndex"))
                .ToArray());
    }

    [Fact]
    public async Task GetUsers_DefaultCursorCountAboveTheMaximum_ReturnsTheMaximumAndContinuesWithTheSameCount()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new ScimSearchOptions
            {
                DefaultPageSize = 2,
                MaximumPageSize = 2,
            },
            cancellationToken);

        // Act
        var (firstStatus, first) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?count=3&sortBy=userName",
            cancellationToken);

        var cursor = Text(first, "nextCursor");
        var (nextStatus, next) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?cursor=" + cursor + "&count=3&sortBy=userName",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, firstStatus);
        Assert.Equal(["alice", "bob"], UserNames(first));
        Assert.Equal(2, Integer(first, "itemsPerPage"));
        Assert.Equal(HttpStatusCode.OK, nextStatus);
        Assert.Equal(["carol"], UserNames(next));
    }
}
