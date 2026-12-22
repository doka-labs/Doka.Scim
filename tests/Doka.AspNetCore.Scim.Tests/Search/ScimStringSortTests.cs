using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimStringSortTests
{
    [Theory]
    [InlineData("sortBy=userName", "alice,Bob,carol")]
    [InlineData("sortBy=userName&sortOrder=ascending", "alice,Bob,carol")]
    [InlineData("sortBy=userName&sortOrder=descending", "carol,Bob,alice")]
    public async Task GetUsers_SortByACaseInsensitiveAttribute_OrdersWithoutRegardToCaseAndAscendingByDefault(
        string query,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(HttpMethod.Get, "/Users?" + query, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(expected, string.Join(",", Values(page, "userName")));
    }

    [Theory]
    [InlineData(null, "sortBy=externalId", "B,a,b")]
    [InlineData(null, "sortBy=externalId&sortOrder=descending", "b,a,B")]
    [InlineData(ScimTextOrder.CodePoint, "sortBy=externalId", "B,a,b")]
    [InlineData(ScimTextOrder.UnicodeCollation, "sortBy=externalId", "a,b,B")]
    [InlineData(ScimTextOrder.UnicodeCollation, "sortBy=externalId&sortOrder=descending", "B,b,a")]
    public async Task GetUsers_SortByACaseExactAttribute_OrdersByTheConfiguredTextOrder(
        ScimTextOrder? order,
        string query,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken, order);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(HttpMethod.Get, "/Users?" + query, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(expected, string.Join(",", Values(page, "externalId")));
    }

    private static async Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken,
        ScimTextOrder? order = null
    )
    {
        var issued = 0;

        // WHY: Increasing identifiers in creation order fix the order of values that compare equal, so a
        // case-insensitive sort of the case-exact values would place "B" before "b".
        var policy = new ScimProviderTestPolicy
        {
            TextOrder = order,
            ConfigureServices = services => services.AddScoped(_ => new ScimResourceIdAllocator((_, _, _)
                => "id-" + Interlocked.Increment(ref issued))),
        };

        var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await host.CreateUserAsync("Bob", cancellationToken, ""","externalId":"B" """);
        await host.CreateUserAsync("carol", cancellationToken, ""","externalId":"b" """);
        await host.CreateUserAsync("alice", cancellationToken, ""","externalId":"a" """);

        return host;
    }

    private static string[] Values(
        JsonElement page,
        string field
    ) => page
        .GetProperty("Resources")
        .EnumerateArray()
        .Select(resource => Assert.IsType<string>(
            resource
                .GetProperty(field)
                .GetString(),
            exactMatch: false))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
