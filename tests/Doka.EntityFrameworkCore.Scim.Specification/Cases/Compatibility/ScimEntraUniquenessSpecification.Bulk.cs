namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraUniquenessSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task Bulk_PartsThatViolateARule_GetTheirOwnErrorWhileTheOtherPartsKeepTheirResult(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken);
        var other = await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Other"), Source, cancellationToken);
        var user = await host.CreateAsync("Users", ScimEntraRuleHost.User("demo", OneWork), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var parts = await BulkAsync(
            host,
            null,
            [
                Part("POST", "/Groups", ScimEntraRuleHost.Group("TEAM")),
                Part("POST", "/Groups", ScimEntraRuleHost.Group("Fresh")),
                Part("POST", "/Groups", ScimEntraRuleHost.Group("FRESH")),
                Part("PUT", "/Groups/" + other, ScimEntraRuleHost.Group("team")),
                Part("PATCH", "/Users/" + user, ScimEntraRuleHost.Patch("add", "emails", TwoWork)),
                Part("POST", "/Users", ScimEntraRuleHost.User("next", OneWork)),
            ],
            cancellationToken);

        // Assert
        Assert.Equal(6, parts.Length);
        AssertGroupConflict(parts[0]);
        AssertStatus("201", parts[1]);

        // WHY: The third part repeats the name the second part of the same request has just stored.
        AssertGroupConflict(parts[2]);
        AssertGroupConflict(parts[3]);
        Assert.Equal(
            ("400", "invalidValue", ScimEntraRuleHost.EmailDetail),
            ScimEntraRuleHost.ErrorBody(
                parts[4]
                    .GetProperty("response")));

        AssertStatus("400", parts[4]);
        AssertStatus("201", parts[5]);
        Assert.Equal(3, await CountAsync(host, "Groups", Source, cancellationToken));
        Assert.Equal(2, await CountAsync(host, "Users", Source, cancellationToken));
        Assert.Equal("Other", await NameAsync(host, "Groups/" + other, Source, cancellationToken));
        var kept = await host.SendAsync(
            HttpMethod.Get,
            "Users/" + user,
            null,
            HttpStatusCode.OK,
            Source,
            cancellationToken);

        Assert.Equal(
            1,
            kept
                .GetProperty("emails")
                .GetArrayLength());
    }

    [Theory]
    [DatabaseLines]
    public async Task Bulk_FirstRuleErrorReachesTheThreshold_SkipsEveryLaterPart(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var parts = await BulkAsync(
            host,
            1,
            [
                Part("POST", "/Groups", ScimEntraRuleHost.Group("TEAM")),
                Part("POST", "/Groups", ScimEntraRuleHost.Group("Fresh")),
                Part("POST", "/Groups", ScimEntraRuleHost.Group("team")),
                Part("POST", "/Groups", ScimEntraRuleHost.Group("Late")),
            ],
            cancellationToken);

        // Assert
        Assert.Equal(4, parts.Length);
        AssertGroupConflict(parts[0]);
        Assert.All(parts.Skip(1), AssertSkipped);

        // WHY: Only the group that existed before and the parts accepted before the threshold are stored.
        Assert.Equal(1, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Bulk_SecondRuleErrorReachesTheThreshold_SkipsOnlyThePartAfterIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartHostAsync(database, cancellationToken);
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken);
        await ActivateAsync(host, Source, cancellationToken);

        // Act
        var parts = await BulkAsync(
            host,
            2,
            [
                Part("POST", "/Groups", ScimEntraRuleHost.Group("TEAM")),
                Part("POST", "/Groups", ScimEntraRuleHost.Group("Fresh")),
                Part("POST", "/Groups", ScimEntraRuleHost.Group("team")),
                Part("POST", "/Groups", ScimEntraRuleHost.Group("Late")),
            ],
            cancellationToken);

        // Assert
        Assert.Equal(4, parts.Length);
        AssertGroupConflict(parts[0]);
        AssertStatus("201", parts[1]);
        AssertGroupConflict(parts[2]);
        AssertSkipped(parts[3]);

        // WHY: Only the group that existed before and the parts accepted before the threshold are stored.
        Assert.Equal(2, await CountAsync(host, "Groups", Source, cancellationToken));
    }

    private static void AssertSkipped(
        JsonElement part
    )
    {
        AssertStatus("424", part);
        Assert.Equal(
            ("424", null, "The Bulk error threshold was reached before this operation."),
            ScimEntraRuleHost.ErrorBody(part.GetProperty("response")));
    }

    private static string Part(
        string method,
        string path,
        string data
    ) => $$"""{"method":"{{method}}","path":"{{path}}","bulkId":"{{Guid.NewGuid():N}}","data":{{data}}}""";

    private static async Task<JsonElement[]> BulkAsync(
        ScimEntraRuleHost host,
        int? failOnErrors,
        string[] parts,
        CancellationToken cancellationToken
    )
    {
        var limit = failOnErrors is { } errors
            ? "\"failOnErrors\":" + errors.ToString(CultureInfo.InvariantCulture) + ","
            : "";

        var body = "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:BulkRequest\"],"
            + limit
            + "\"Operations\":["
            + string.Join(',', parts)
            + "]}";

        var response = await host.SendAsync(
            HttpMethod.Post,
            "Bulk",
            body,
            HttpStatusCode.OK,
            Source,
            cancellationToken);

        return response
            .GetProperty("Operations")
            .EnumerateArray()

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static void AssertStatus(
        string status,
        JsonElement part
    ) => Assert.Equal(
        status,
        part
            .GetProperty("status")
            .GetString());

    private static void AssertGroupConflict(
        JsonElement part
    )
    {
        AssertStatus("409", part);
        Assert.Equal(
            ("409", "uniqueness", ScimEntraRuleHost.GroupDetail),
            ScimEntraRuleHost.ErrorBody(part.GetProperty("response")));
    }
}
