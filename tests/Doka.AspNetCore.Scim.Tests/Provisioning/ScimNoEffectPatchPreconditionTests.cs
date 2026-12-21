using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimNoEffectPatchPreconditionTests
{
    private const string RemoveAbsentNickName =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"remove","path":"nickName"}]}""";

    private const string ReplaceWithTheStoredName =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"Shown"}]}""";

    [Theory]
    [InlineData(RemoveAbsentNickName)]
    [InlineData(ReplaceWithTheStoredName)]
    public async Task PatchUser_ChangeWithoutEffectUnderAnObsoleteIfMatch_Returns412WithoutEffect(
        string patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await PatchAsync(host, id, patch, "W/\"obsolete\"", cancellationToken);
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        var error = document.RootElement;
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(
            "412",
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.Equal(
            "A request precondition was not met.",
            error
                .GetProperty("detail")
                .GetString());

        Assert.Equal(
            version,
            after
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData(RemoveAbsentNickName)]
    [InlineData(ReplaceWithTheStoredName)]
    public async Task PatchUser_ChangeWithoutEffectUnderTheCurrentIfMatch_SucceedsAndKeepsTheVersion(
        string patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        using var response = await PatchAsync(host, id, patch, version, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            version,
            after
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData(RemoveAbsentNickName)]
    [InlineData(ReplaceWithTheStoredName)]
    public async Task PostBulk_PatchWithoutEffectUnderAnObsoleteVersion_Returns412WithoutEffect(
        string patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var operation = await BulkPatchAsync(host, id, patch, "W/\"obsolete\"", cancellationToken);
        var after = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            "412",
            operation
                .GetProperty("status")
                .GetString());

        ScimTestExchange.AssertError(
            operation.GetProperty("response"),
            "412",
            null,
            "A request precondition was not met.");

        Assert.Equal(version, after.Version());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData(RemoveAbsentNickName)]
    [InlineData(ReplaceWithTheStoredName)]
    public async Task PostBulk_PatchWithoutEffectUnderTheCurrentVersion_Returns200AndKeepsTheVersion(
        string patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var operation = await BulkPatchAsync(host, id, patch, version, cancellationToken);
        var after = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            "200",
            operation
                .GetProperty("status")
                .GetString());

        Assert.Equal(version, after.Version());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    private static async Task<(string Id, string Version)> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var user = await host.CreateUserAsync("subject", cancellationToken, ""","displayName":"Shown" """);

        return (Assert.IsType<string>(
            user
                .GetProperty("id")
                .GetString(),
            exactMatch: false), Assert.IsType<string>(
            user
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            exactMatch: false));
    }

    private static async Task<JsonElement> BulkPatchAsync(
        ScimProviderTestHost host,
        string id,
        string patch,
        string version,
        CancellationToken cancellationToken
    )
    {
        var operation = JsonSerializer.Serialize(
            new
            {
                method = "PATCH",
                path = "/Users/" + id,
                version,
                data = JsonSerializer.Deserialize<JsonElement>(patch),
            });

        var answer = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":[{{operation}}]}""");

        return answer
            .GetProperty("Operations")[0];
    }

    private static async Task<HttpResponseMessage> PatchAsync(
        ScimProviderTestHost host,
        string id,
        string patch,
        string ifMatch,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Patch,
            new Uri(ScimProviderTestHost.BasePath + "/Users/" + id, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        request.Content = new StringContent(patch, Encoding.UTF8, "application/scim+json");

        return await host.Client.SendAsync(request, cancellationToken);
    }
}
