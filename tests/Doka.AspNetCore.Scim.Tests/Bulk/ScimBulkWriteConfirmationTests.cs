using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed class ScimBulkWriteConfirmationTests
{
    private const string PreconditionDetail = "A request precondition was not met.";

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    public async Task PostBulk_WriteRepeatedUnderItsLogicalWrite_ConfirmsTheCommitWithoutJournalOrDeliveryRow(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(bound: true), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var operation = method == "PUT"
            ? Replace(id, version)
            : Patch(id, version);

        var before = await CountsAsync(host, cancellationToken);
        var first = await BulkAsync(host, operation, cancellationToken);
        var afterCommit = await CountsAsync(host, cancellationToken);

        // Act
        var repeated = await BulkAsync(host, operation, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("200", Text(first, "status"));
        Assert.Equal((before.Journal + 1, before.Outbox + 1), afterCommit);
        Assert.Equal(first.GetRawText(), repeated.GetRawText());
        Assert.Equal(Text(first, "version"), Text(after.GetProperty("meta"), "version"));
        Assert.Equal(afterCommit, await CountsAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task PostBulk_PatchRepeatedWithoutAnAcceptedProof_Returns412WithoutEffect(
        bool bound,
        bool strict
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(bound);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var first = await BulkAsync(host, Patch(id, version), cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);
        policy.StrictWritePreconditions = strict;

        // Act
        var repeated = await BulkAsync(host, Patch(id, version), cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("412", Text(repeated, "status"));
        Assert.False(repeated.TryGetProperty("version", out _));
        AssertError(repeated.GetProperty("response"), "412", PreconditionDetail);
        Assert.Equal(Text(first, "version"), Text(after.GetProperty("meta"), "version"));
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Fact]
    public async Task PostBulk_PatchRepeatedAfterTheKeyRingWasLost_Returns503ForThePartWithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var keys = new ScimReplaceableKeyRing();
        await using var host = await ScimProviderTestHost.StartAsync(Policy(bound: true, keys), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var first = await BulkAsync(host, Patch(id, version), cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);
        keys.Replace();

        // Act
        var repeated = await BulkAsync(host, Patch(id, version), cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("503", Text(repeated, "status"));
        Assert.Equal(Text(first, "location"), Text(repeated, "location"));
        Assert.False(repeated.TryGetProperty("version", out _));
        AssertError(repeated.GetProperty("response"), "503", "Conditional write evidence protection is unavailable.");

        Assert.Equal(Text(first, "version"), Text(after.GetProperty("meta"), "version"));
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Fact]
    public async Task PostBulk_DeleteRepeatedUnderItsLogicalWrite_Returns404WithoutJournalOrDeliveryRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(bound: true), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var delete = $$"""{"method":"DELETE","path":"/Users/{{id}}","version":{{JsonSerializer.Serialize(version)}}}""";
        var before = await CountsAsync(host, cancellationToken);
        var first = await BulkAsync(host, delete, cancellationToken);
        var afterDelete = await CountsAsync(host, cancellationToken);

        // Act
        var repeated = await BulkAsync(host, delete, cancellationToken);

        // Assert
        Assert.Equal("204", Text(first, "status"));
        Assert.Equal((before.Journal + 1, before.Outbox + 1), afterDelete);
        Assert.Equal("404", Text(repeated, "status"));
        AssertError(repeated.GetProperty("response"), "404", "Resource not found.");
        Assert.Equal(afterDelete, await CountsAsync(host, cancellationToken));
    }

    private static ScimProviderTestPolicy Policy(
        bool bound,
        IDataProtectionProvider? keys = null
    ) => new()
    {
        LogicalWrite = bound
            ? new ScimLogicalWriteIdentity("bulk-message", "incarnation", "revision")
            : null,
        DeliveryProfile = new ScimDeliveryProfile(
            ScimProviderTestPolicy.TenantId,
            ScimProviderTestPolicy.SourceId,
            "downstream",
            "identity",
            1,
            ScimIdentityResourceTypes.User,
            [new ScimFilterPath(null, "userName", null), new ScimFilterPath(null, "displayName", null)]),
        ConfigureServices = keys is null
            ? null
            : services => services.AddSingleton(keys),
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

    private static async Task<(int Journal, int Outbox)> CountsAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => (await host.CountAsync<ScimJournalEntry>(cancellationToken),
        await host.CountAsync<ScimDeliveryMessage>(cancellationToken));

    private static async Task<JsonElement> BulkAsync(
        ScimProviderTestHost host,
        string operation,
        CancellationToken cancellationToken
    )
    {
        var response = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{{operation}}]}""");

        return response
            .GetProperty("Operations")[0];
    }

    private static string Patch(
        string id,
        string version
    ) => $$$"""
        {"method":"PATCH","path":"/Users/{{{id}}}","version":{{{JsonSerializer.Serialize(version)}}},
        "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
        "path":"displayName","value":"Changed"}]}}
        """;

    private static string Replace(
        string id,
        string version
    ) => $$$"""
        {"method":"PUT","path":"/Users/{{{id}}}","version":{{{JsonSerializer.Serialize(version)}}},
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject","displayName":"Changed"}}
        """;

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
