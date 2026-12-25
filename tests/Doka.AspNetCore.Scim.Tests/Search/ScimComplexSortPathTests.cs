using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimComplexSortPathTests
{
    private const string Unavailable = "The search path is unavailable for this resource type.";

    [Theory]
    [InlineData("/Users?sortBy=name")]
    [InlineData("/Users?sortBy=name&sortOrder=descending")]
    [InlineData("/Users?sortBy=emails")]
    [InlineData("/Users?sortBy=addresses")]
    [InlineData("/Users?sortBy=meta")]
    [InlineData("/Groups?sortBy=members")]
    public async Task GetSearch_SortByAComplexAttributeWithoutSubAttribute_Returns400InvalidFilter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, target, cancellationToken);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", "invalidFilter", Unavailable);
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("/Users/.search")]
    [InlineData("/.search")]
    public async Task PostSearch_SortByAComplexAttributeWithoutSubAttribute_Returns400InvalidFilter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        const string body = $$"""{"schemas":["{{ScimTestExchange.SearchSchema}}"],"sortBy":"name"}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, target, cancellationToken, body);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", "invalidFilter", Unavailable);
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("/Users?sortBy=name.familyName")]
    [InlineData("/Users?sortBy=emails.value")]
    [InlineData("/Users?sortBy=meta.created")]
    public async Task GetSearch_SortByASubAttributeOfAComplexAttribute_ReturnsTheResources(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await CreateAsync(host, cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(HttpMethod.Get, target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            1,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    private static Task<JsonElement> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => host.CreateUserAsync(
        "sorted",
        cancellationToken,
        ""","name":{"familyName":"Family"},"emails":[{"value":"sorted@example.com"}]""");
}
