using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimOrderingFilterTypeTests
{
    private const string AssetSchema = "urn:example:params:scim:schemas:Asset";
    private const string Incompatible = "The selector is incompatible with its element schema.";

    private static readonly ScimResourceTypeDefinition s_asset = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            AssetSchema,
            "Asset",
            [
                new ScimAttributeDefinition("payload", ScimAttributeType.Binary),
                new ScimAttributeDefinition("enabled", ScimAttributeType.Boolean),
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("rank", ScimAttributeType.WholeNumber),
                new ScimAttributeDefinition("due", ScimAttributeType.DateTime),
            ]));

    [Theory]
    [InlineData("/Assets", "enabled gt false")]
    [InlineData("/Assets", "enabled ge true")]
    [InlineData("/Assets", "enabled lt true")]
    [InlineData("/Assets", "enabled le true")]
    [InlineData("/Assets", "payload gt \"AQ==\"")]
    [InlineData("/Assets", "payload ge \"AQID\"")]
    [InlineData("/Assets", "payload lt \"AQ==\"")]
    [InlineData("/Assets", "payload le \"AQID\"")]
    [InlineData("/Users", "active gt false")]
    [InlineData("/Users", "active lt true")]
    public async Task GetSearch_OrderingComparisonOfABooleanOrBinaryAttribute_Returns400InvalidFilter(
        string collection,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            collection + "?filter=" + Uri.EscapeDataString(filter),
            cancellationToken);

        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", "invalidFilter", Incompatible);
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("/Assets/.search", "enabled gt false")]
    [InlineData("/Assets/.search", "payload lt \\\"AQ==\\\"")]
    [InlineData("/Users/.search", "active ge true")]
    [InlineData("/.search", "active le true")]
    public async Task PostSearch_OrderingComparisonOfABooleanOrBinaryAttribute_Returns400InvalidFilter(
        string target,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var body = $$"""{"schemas":["{{ScimTestExchange.SearchSchema}}"],"filter":"{{filter}}"}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, target, cancellationToken, body);
        var error = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        ScimTestExchange.AssertError(error, "400", "invalidFilter", Incompatible);
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("enabled eq true", "first")]
    [InlineData("enabled eq false", "second")]
    [InlineData("payload eq \"AQID\"", "first")]
    [InlineData("payload ne \"AQID\"", "second")]
    [InlineData("label gt \"first\"", "second")]
    [InlineData("label lt \"second\"", "first")]
    [InlineData("label ge \"second\"", "second")]
    [InlineData("label le \"first\"", "first")]
    public async Task GetSearch_EqualityOfABooleanOrBinaryAndOrderingOfAText_ReturnsTheMatchingResource(
        string filter,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Assets?filter=" + Uri.EscapeDataString(filter),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            expected,
            Assert
                .Single(
                    page
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("label")
                .GetString());
    }

    [Theory]
    [InlineData("rank gt 9", "second")]
    [InlineData("rank ge 10", "second")]
    [InlineData("rank lt 10", "first")]
    [InlineData("rank le 9", "first")]
    [InlineData("due gt \"2026-01-01T08:30:00Z\"", "second")]
    [InlineData("due ge \"2026-01-01T09:00:00Z\"", "second")]
    [InlineData("due lt \"2026-01-01T09:00:00Z\"", "first")]
    [InlineData("due le \"2026-01-01T08:00:00Z\"", "first")]
    public async Task GetSearch_OrderingOfAnIntegerOrDateTime_ComparesNumericallyAndChronologically(
        string filter,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (pageStatus, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Assets?filter=" + Uri.EscapeDataString(filter),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, pageStatus);
        Assert.Equal(
            expected,
            Assert
                .Single(
                    page
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("label")
                .GetString());
    }

    private static async Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_asset],
        };

        policy.ProvisionedTypes.Add(s_asset.Name);
        var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await host.CreateUserAsync("enabled", cancellationToken, ""","active":true""");
        await CreateAssetAsync(
            host,
            """ "payload":"AQID","enabled":true,"label":"first","rank":9,"due":"2026-01-01T10:00:00+02:00" """,
            cancellationToken);

        await CreateAssetAsync(
            host,
            """ "payload":"BAUG","enabled":false,"label":"second","rank":10,"due":"2026-01-01T09:00:00Z" """,
            cancellationToken);

        return host;
    }

    private static Task<JsonElement> CreateAssetAsync(
        ScimProviderTestHost host,
        string members,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Post,
        s_asset.Endpoint,
        HttpStatusCode.Created,
        cancellationToken,
        $$"""{"schemas":["{{AssetSchema}}"],{{members.Trim()}}}""");
}
