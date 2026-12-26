using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimNestingLimitTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const int DefaultDepth = 64;

    [Fact]
    public async Task PutUser_BodyAtTheNestingLimit_ReplacesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        var path = await CreateAsync(host, cancellationToken);

        // Act
        var (status, replaced) = await host.AnswerAsync(
            HttpMethod.Put,
            path,
            cancellationToken,
            NestedUser(DefaultDepth));

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            "nested",
            replaced
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task PutUser_BodyBeyondTheNestingLimit_Returns400AndKeepsResourceJournalAndDelivery()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        var path = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var delivery = await host.CountAsync<ScimDeliveryMessage>(cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(HttpMethod.Put, path, cancellationToken, NestedUser(DefaultDepth + 1));

        var (_, after) = await host.AnswerAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "existing",
            after
                .GetProperty("userName")
                .GetString());

        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(delivery, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    [Theory]
    [InlineData("\\u005b")]
    [InlineData("\\u007b")]
    [InlineData("\\\"[")]
    public async Task PostUser_EscapedBracketsInsideAString_AddNoNesting(
        string bracket
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        var text = string.Concat(Enumerable.Repeat(bracket, DefaultDepth + 1));
        var body = $$"""{"schemas":["{{UserSchema}}"],"userName":"escaped","displayName":"{{text}}"}""";

        // Act
        var (status, created) = await host.AnswerAsync(HttpMethod.Post, "/Users", cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(
            string.Concat(Enumerable.Repeat(JsonSerializer.Deserialize<string>($"\"{bracket}\""), DefaultDepth + 1)),
            created
                .GetProperty("displayName")
                .GetString());
    }

    private static ScimProviderTestPolicy Policy() => new()
    {
        DeliveryProfile = new ScimDeliveryProfile(
            ScimProviderTestPolicy.TenantId,
            ScimProviderTestPolicy.SourceId,
            "downstream",
            "identity",
            1,
            ScimIdentityResourceTypes.User,
            [new ScimFilterPath(null, "userName", null)]),
    };

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => "/Users/"
        + (await host.CreateUserAsync("existing", cancellationToken))
        .GetProperty("id")
        .GetString();

    // WHY: The user object itself is the first container, so the unknown property contributes the others.
    private static string NestedUser(
        int depth
    ) => $$"""{"schemas":["{{UserSchema}}"],"userName":"nested","ignored":"""
        + new string('[', depth - 1)
        + new string(']', depth - 1)
        + "}";
}
