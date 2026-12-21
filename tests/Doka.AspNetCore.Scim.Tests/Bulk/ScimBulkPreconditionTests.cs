using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed class ScimBulkPreconditionTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string PreconditionDetail = "A request precondition was not met.";

    [Fact]
    public async Task PostBulk_SecondPatchNamesTheVersionBeforeTheFirst_Returns412AndKeepsTheFirstState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Delivering(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var outbox = await host.CountAsync<ScimDeliveryMessage>(cancellationToken);

        // Act
        var operations = await BulkAsync(
            host,
            Patch(id, "displayName", "First", version) + "," + Patch(id, "displayName", "Second", version),
            cancellationToken);

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var rejected = operations[1];

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("200", Text(operations[0], "status"));
        Assert.NotEqual(version, Text(operations[0], "version"));
        Assert.Equal("412", Text(rejected, "status"));
        Assert.Equal(Text(operations[0], "location"), Text(rejected, "location"));
        Assert.False(rejected.TryGetProperty("version", out _));
        AssertError(rejected.GetProperty("response"), "412", PreconditionDetail);
        Assert.Equal("First", Text(after, "displayName"));
        Assert.Equal(Text(operations[0], "version"), Text(after.GetProperty("meta"), "version"));
        Assert.Equal(journal + 1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(outbox + 1, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    [Fact]
    public async Task PostBulk_PatchNamesTheVersionOfThePrecedingBulkPart_Returns200AndStoresTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Delivering(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var first = await BulkAsync(host, Patch(id, "displayName", "First", version), cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var outbox = await host.CountAsync<ScimDeliveryMessage>(cancellationToken);

        // Act
        var operations = await BulkAsync(
            host,
            Patch(id, "displayName", "Second", Text(first[0], "version")),
            cancellationToken);

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("200", Text(operations[0], "status"));
        Assert.Equal("Second", Text(after, "displayName"));
        Assert.Equal(journal + 1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(outbox + 1, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    [Fact]
    public async Task PostBulk_DeleteNamesTheVersionBeforeAPrecedingPatch_Returns412AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Delivering(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var outbox = await host.CountAsync<ScimDeliveryMessage>(cancellationToken);

        // Act
        var operations = await BulkAsync(
            host,
            Patch(id, "displayName", "First", null) + "," + Delete(id, version),
            cancellationToken);

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("200", Text(operations[0], "status"));
        Assert.Equal("412", Text(operations[1], "status"));
        AssertError(
            operations[1]
                .GetProperty("response"),
            "412",
            PreconditionDetail);

        Assert.Equal("First", Text(after, "displayName"));
        Assert.Equal(journal + 1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(outbox + 1, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task PostBulk_PartWithAnObsoleteVersion_StoresNeitherJournalNorDeliveryRow(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Delivering(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var current = await BulkAsync(host, Patch(id, "displayName", "Stored", version), cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var outbox = await host.CountAsync<ScimDeliveryMessage>(cancellationToken);
        var operation = method switch
        {
            "PATCH" => Patch(id, "displayName", "Rejected", version),
            "PUT" => Replace(id, "rejected", version),
            _ => Delete(id, version),
        };

        // Act
        var operations = await BulkAsync(host, operation, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("412", Text(operations[0], "status"));
        AssertError(
            operations[0]
                .GetProperty("response"),
            "412",
            PreconditionDetail);

        Assert.Equal("Stored", Text(after, "displayName"));
        Assert.Equal("subject", Text(after, "userName"));
        Assert.Equal(Text(current[0], "version"), Text(after.GetProperty("meta"), "version"));
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(outbox, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    [Theory]
    [InlineData("PATCH", "200")]
    [InlineData("PUT", "200")]
    [InlineData("DELETE", "204")]
    public async Task PostBulk_PartWithTheCurrentVersion_StoresOneJournalAndOneDeliveryRow(
        string method,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Delivering(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var outbox = await host.CountAsync<ScimDeliveryMessage>(cancellationToken);
        var operation = method switch
        {
            "PATCH" => Patch(id, "displayName", "Accepted", version),
            "PUT" => Replace(id, "accepted", version),
            _ => Delete(id, version),
        };

        // Act
        var operations = await BulkAsync(host, operation, cancellationToken);

        // Assert
        Assert.Equal(status, Text(operations[0], "status"));
        Assert.Equal(journal + 1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
        Assert.Equal(outbox + 1, await host.CountAsync<ScimDeliveryMessage>(cancellationToken));
    }

    [Fact]
    public async Task PostBulk_TwoPatchesOfOneUser_ReturnsEachIntermediateStateWithItsOwnVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);

        // Act
        var operations = await BulkAsync(
            host,
            Patch(id, "displayName", "Shown", null) + "," + Patch(id, "nickName", "Nick", null),
            cancellationToken);

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var first = operations[0]
            .GetProperty("response");

        var second = operations[1]
            .GetProperty("response");

        string?[] versions = [version, Text(operations[0], "version"), Text(operations[1], "version")];

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("200", Text(operations[0], "status"));
        Assert.Equal("200", Text(operations[1], "status"));
        Assert.Equal("Shown", Text(first, "displayName"));
        Assert.False(first.TryGetProperty("nickName", out _));
        Assert.Equal("Shown", Text(second, "displayName"));
        Assert.Equal("Nick", Text(second, "nickName"));
        Assert.Equal(
            3,
            versions
                .Distinct(StringComparer.Ordinal)
                .Count());

        Assert.Equal(versions[1], Text(first.GetProperty("meta"), "version"));
        Assert.Equal(versions[2], Text(second.GetProperty("meta"), "version"));
        Assert.Equal(versions[2], Text(after.GetProperty("meta"), "version"));
        Assert.Equal(second.GetRawText(), after.GetRawText());
    }

    [Fact]
    public async Task PostBulk_PatchAfterAPutOfOneUser_ReturnsTheReplacedStateWithoutTheLaterChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        var operations = await BulkAsync(
            host,
            Replace(id, "replaced", null) + "," + Patch(id, "userName", "patched", null),
            cancellationToken);

        var first = operations[0]
            .GetProperty("response");

        var second = operations[1]
            .GetProperty("response");

        // Assert
        Assert.Equal("replaced", Text(first, "userName"));
        Assert.Equal("patched", Text(second, "userName"));
        Assert.NotEqual(Text(operations[0], "version"), Text(operations[1], "version"));
        Assert.Equal(Text(operations[0], "version"), Text(first.GetProperty("meta"), "version"));
        Assert.Equal(Text(operations[1], "version"), Text(second.GetProperty("meta"), "version"));
    }

    private static ScimProviderTestPolicy Delivering() => new()
    {
        DeliveryProfile = new ScimDeliveryProfile(
            ScimProviderTestPolicy.TenantId,
            ScimProviderTestPolicy.SourceId,
            "downstream",
            "identity",
            1,
            ScimIdentityResourceTypes.User,
            [new ScimFilterPath(null, "userName", null), new ScimFilterPath(null, "displayName", null)]),
    };

    private static async Task<(string Id, string Version)> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var user = await host.CreateUserAsync("subject", cancellationToken);
        return (Assert.IsType<string>(Text(user, "id"), exactMatch: false),
            Assert.IsType<string>(Text(user.GetProperty("meta"), "version"), exactMatch: false));
    }

    private static async Task<JsonElement> BulkAsync(
        ScimProviderTestHost host,
        string operations,
        CancellationToken cancellationToken
    )
    {
        var response = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{{operations}}]}""");

        return response.GetProperty("Operations");
    }

    private static string Patch(
        string id,
        string attribute,
        string value,
        string? version
    ) => $$$"""
        {"method":"PATCH","path":"/Users/{{{id}}}"{{{VersionMember(version)}}},
        "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
        "path":"{{{attribute}}}","value":"{{{value}}}"}]}}
        """;

    private static string Replace(
        string id,
        string userName,
        string? version
    ) => $$$"""
        {"method":"PUT","path":"/Users/{{{id}}}"{{{VersionMember(version)}}},"data":{"schemas":["{{{UserSchema}}}"],
        "userName":"{{{userName}}}"}}
        """;

    private static string Delete(
        string id,
        string? version
    ) => $$"""{"method":"DELETE","path":"/Users/{{id}}"{{VersionMember(version)}}}""";

    private static string VersionMember(
        string? version
    ) => version is null
        ? ""
        : ",\"version\":" + JsonSerializer.Serialize(version);

    private static void AssertError(
        JsonElement error,
        string status,
        string detail
    )
    {
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(status, Text(error, "status"));
        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.Equal(detail, Text(error, "detail"));
    }

    private static string? Text(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;
}
