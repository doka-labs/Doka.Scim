using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimQueryResponseTests
{
    private const string ListSchema = "urn:ietf:params:scim:api:messages:2.0:ListResponse";

    [Fact]
    public async Task GetUsers_IndexPageSmallerThanTheMatches_ReturnsAListResponseWithTotalPageSizeAndIndex()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?sortBy=userName&startIndex=2&count=1",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            ListSchema,
            Assert
                .Single(
                    page
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            3,
            page
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            1,
            page
                .GetProperty("itemsPerPage")
                .GetInt32());

        Assert.Equal(
            2,
            page
                .GetProperty("startIndex")
                .GetInt32());

        Assert.Equal(["bert"], UserNames(page));
    }

    [Theory]
    [InlineData("/Users?startIndex=1&filter=userName%20eq%20%22nobody%22")]
    [InlineData("/Users?filter=userName%20eq%20%22nobody%22")]
    public async Task GetUsers_FilterWithoutMatches_Returns200WithZeroTotalResults(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(HttpMethod.Get, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            ListSchema,
            Assert
                .Single(
                    page
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            0,
            page
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Empty(UserNames(page));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task GetUsers_StartIndexOfOneOrLess_StartsAtTheFirstResult(
        string startIndex
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?sortBy=userName&count=1&startIndex=" + startIndex,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            1,
            page
                .GetProperty("startIndex")
                .GetInt32());

        Assert.Equal(["anna"], UserNames(page));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task GetUsers_ZeroOrNegativeCount_ReturnsOnlyTheTotal(
        string count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?startIndex=1&count=" + count,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            3,
            page
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            0,
            page
                .GetProperty("itemsPerPage")
                .GetInt32());

        Assert.Empty(UserNames(page));
    }

    [Theory]
    [InlineData(1, new[] { "anna" })]
    [InlineData(2, new[] { "anna", "bert" })]
    [InlineData(3, new[] { "anna", "bert", "carl" })]
    [InlineData(4, new[] { "anna", "bert", "carl" })]
    public async Task GetUsers_Count_ReturnsNoMoreResourcesThanRequested(
        int count,
        string[] expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?sortBy=userName&startIndex=1&count=" + count,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(expected, UserNames(page));
        Assert.Equal(
            expected.Length,
            page
                .GetProperty("itemsPerPage")
                .GetInt32());

        Assert.Equal(
            3,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    private static async Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("carl", cancellationToken, ""","title":"Lead","displayName":"Carl" """);
        await host.CreateUserAsync("anna", cancellationToken, ""","title":"Engineer","displayName":"Anna" """);
        await host.CreateUserAsync("bert", cancellationToken, ""","displayName":"Bert" """);

        return host;
    }

    private static string[] UserNames(
        JsonElement page
    ) => page.TryGetProperty("Resources", out var resources)
        ? resources
            .EnumerateArray()
            .Select(resource => Assert.IsType<string>(
                resource
                    .GetProperty("userName")
                    .GetString(),
                exactMatch: false))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];
}
