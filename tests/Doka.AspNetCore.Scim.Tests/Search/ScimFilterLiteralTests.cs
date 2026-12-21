using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimFilterLiteralTests
{
    public static TheoryData<string, string> QuerySyntaxLiterals() => new()
    {
        { "eq", "x' OR '1'='1" },
        { "eq", "x\" OR \"1\"=\"1" },
        { "eq", "'; DELETE FROM users; --" },
        { "sw", "%" },
        { "sw", "_" },
        { "co", "%' OR 1=1 --" },
        { "ew", "\\" },
    };

    [Theory]
    [MemberData(nameof(QuerySyntaxLiterals))]
    public async Task GetUsers_LiteralCarryingQuerySyntaxThatNoValueContains_ReturnsNoUserAndChangesNothing(
        string comparison,
        string literal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("alice", cancellationToken, ",\"displayName\":\"Alice\"");
        await host.CreateUserAsync("bob", cancellationToken, ",\"displayName\":\"Bob\"");
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var page = await SearchAsync(host, comparison, literal, cancellationToken);

        // Assert
        Assert.Equal(
            0,
            page
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(2, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(QuerySyntaxLiterals))]
    public async Task GetUsers_LiteralCarryingQuerySyntaxThatOneValueContains_ReturnsOnlyThatUser(
        string comparison,
        string literal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("alice", cancellationToken, ",\"displayName\":\"Alice\"");
        var stored = (await host.CreateUserAsync(
            "holder",
            cancellationToken,
            ",\"displayName\":" + JsonSerializer.Serialize(literal))).Id();

        // Act
        var page = await SearchAsync(host, comparison, literal, cancellationToken);

        // Assert
        var match = Assert.Single(
            page
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(stored, match.Id());
        Assert.Equal(2, await host.CountAsync<ScimUser>(cancellationToken));
    }

    private static Task<JsonElement> SearchAsync(
        ScimProviderTestHost host,
        string comparison,
        string literal,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Get,
        "/Users?filter=" + Uri.EscapeDataString($"displayName {comparison} {JsonSerializer.Serialize(literal)}"),
        HttpStatusCode.OK,
        cancellationToken);
}
