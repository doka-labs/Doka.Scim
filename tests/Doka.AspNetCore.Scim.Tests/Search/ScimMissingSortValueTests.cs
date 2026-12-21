using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimMissingSortValueTests
{
    [Theory]
    [InlineData("displayName")]
    [InlineData("title")]
    [InlineData("name.familyName")]
    public async Task GetUsers_DescendingSortOverAMissingValue_ListsTheResourceWithoutTheValueFirst(
        string sortBy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await CreateAsync(host, sortBy, cancellationToken);

        // Act
        var order = await OrderAsync(host, sortBy, "&sortOrder=descending", cancellationToken);

        // Assert
        Assert.Equal(["without", "high", "low"], order);
    }

    [Theory]
    [InlineData("displayName", "&sortOrder=ascending")]
    [InlineData("displayName", "")]
    [InlineData("title", "&sortOrder=ascending")]
    [InlineData("title", "")]
    [InlineData("name.familyName", "&sortOrder=ascending")]
    [InlineData("name.familyName", "")]
    public async Task GetUsers_AscendingSortOverAMissingValue_ListsTheResourceWithoutTheValueLast(
        string sortBy,
        string sortOrder
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await CreateAsync(host, sortBy, cancellationToken);

        // Act
        var order = await OrderAsync(host, sortBy, sortOrder, cancellationToken);

        // Assert
        Assert.Equal(["low", "high", "without"], order);
    }

    /// <summary>Creates the resource without the value second, so that creation order proves nothing.</summary>
    private static async Task CreateAsync(
        ScimProviderTestHost host,
        string sortBy,
        CancellationToken cancellationToken
    )
    {
        await host.CreateUserAsync("high", cancellationToken, Member(sortBy, "Omega"));
        await host.CreateUserAsync("without", cancellationToken);
        await host.CreateUserAsync("low", cancellationToken, Member(sortBy, "Alpha"));
    }

    private static string Member(
        string sortBy,
        string value
    ) => sortBy == "name.familyName"
        ? $$""","name":{"familyName":"{{value}}"}"""
        : $""","{sortBy}":"{value}" """.TrimEnd();

    private static async Task<string?[]> OrderAsync(
        ScimProviderTestHost host,
        string sortBy,
        string sortOrder,
        CancellationToken cancellationToken
    )
    {
        var page = await host.ReadAsync(
            HttpMethod.Get,
            $"/Users?sortBy={sortBy}{sortOrder}&attributes=userName",
            HttpStatusCode.OK,
            cancellationToken);

        return page
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(resource => resource
                .GetProperty("userName")
                .GetString())

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
