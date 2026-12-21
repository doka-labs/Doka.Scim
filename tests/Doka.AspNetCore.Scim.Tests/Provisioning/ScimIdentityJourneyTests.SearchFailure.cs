namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchUsers_StoreFailure_Returns500ScimErrorWithoutStoreDetails(
        bool usePost
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUserAsync("cache", "search-member", cancellationToken);
        await using var command = await BreakResourceStoreAsync(cancellationToken);

        // Act
        using var failed = await SearchAllUsersAsync(usePost, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        using var failure = await ReadAsync(failed, cancellationToken);
        Assert.Equal(
            "500",
            failure
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    failure
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.DoesNotContain(
            "UnavailableSearchTable",
            failure.RootElement.GetRawText(),
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchUsers_AfterTheStoreRecovers_ReturnsTheUser(
        bool usePost
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateUserAsync("cache", "search-member", cancellationToken);
        await using var command = await BreakResourceStoreAsync(cancellationToken);
        using var failed = await SearchAllUsersAsync(usePost, cancellationToken);
        command.CommandText = "DROP VIEW temp.MyApp_ScimResources";
        await command.ExecuteNonQueryAsync(cancellationToken);

        // Act
        using var recovered = await SearchAllUsersAsync(usePost, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        using var page = await ReadAsync(recovered, cancellationToken);
        Assert.Equal(
            id,
            Assert
                .Single(
                    page
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    private async Task<DbCommand> BreakResourceStoreAsync(
        CancellationToken cancellationToken
    )
    {
        var command = _connection.CreateCommand();
        command.CommandText = "CREATE TEMP VIEW MyApp_ScimResources AS SELECT * FROM UnavailableSearchTable";
        await command.ExecuteNonQueryAsync(cancellationToken);

        return command;
    }

    private Task<HttpResponseMessage> SearchAllUsersAsync(
        bool usePost,
        CancellationToken cancellationToken
    ) => usePost
        ? SendAsync(
            HttpMethod.Post,
            "Users/.search",
            "cache",
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"startIndex":1}""",
            cancellationToken)
        : SendAsync(HttpMethod.Get, "Users?startIndex=1", "cache", cancellationToken);
}
