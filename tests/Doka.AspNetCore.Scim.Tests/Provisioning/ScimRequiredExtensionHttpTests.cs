using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimRequiredExtensionHttpTests
{
    private const string Owner = "urn:example:badge:owner";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private const string UnavailableDetail = "The configured access to this resource type is unavailable.";
    private const int UnreadableEvent = 1603;

    private const string StoredBadge = """
        {"schemas":["urn:example:badge","urn:example:badge:owner"],"label":"kept",
         "urn:example:badge:owner":{"owner":"ada"}}
        """;

    // WHY: An optional extension without values may be withdrawn, so only the required flag refuses this request.
    private const string WithdrawAfterEmptying = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"remove","path":"urn:example:badge:owner:owner"},
                       {"op":"replace","path":"schemas","value":["urn:example:badge"]}]}
        """;

    private const string WithdrawBySchemas = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"schemas","value":["urn:example:badge"]}]}
        """;

    private static readonly ScimResourceTypeDefinition s_badge = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Owner,
                    "Owner",
                    [new ScimAttributeDefinition("owner", ScimAttributeType.Text)]),
                true),
        ]);

    [Fact]
    public async Task GetBadge_GrantReadingTheRequiredExtension_ReturnsTheBadgeWithIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(new ScimTestLog());
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);

        // Act
        var badge = await host.ReadAsync(HttpMethod.Get, "/Badges/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            "ada",
            badge
                .GetProperty(Owner)
                .GetProperty("owner")
                .GetString());
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task SendBadge_GrantWithoutTheRequiredExtension_Returns503AndLogsTheConfigurationError(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = Policy(log);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, "/Badges/" + id, HttpStatusCode.OK, cancellationToken);
        policy.CanReadSchema = schema => schema != Owner;

        // Act
        var (status, error) = await host.AnswerAsync(
            new HttpMethod(method),
            "/Badges/" + id,
            cancellationToken,
            Body(method));

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        AssertUnavailable(error);
        Assert.Contains(log.Entries, entry => entry.EventId == UnreadableEvent);
        policy.CanReadSchema = _ => true;
        var after = await host.ReadAsync(HttpMethod.Get, "/Badges/" + id, HttpStatusCode.OK, cancellationToken);
        Assert.Equal(before.GetRawText(), after.GetRawText());
    }

    [Fact]
    public async Task PostBadge_GrantWithoutTheRequiredExtension_Returns503AndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = Policy(log);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        policy.CanReadSchema = schema => schema != Owner;

        // Act
        var (status, error) = await host.AnswerAsync(HttpMethod.Post, "/Badges", cancellationToken, StoredBadge);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        AssertUnavailable(error);
        Assert.Contains(log.Entries, entry => entry.EventId == UnreadableEvent);
        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task GetBadges_GrantWithoutTheRequiredExtension_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = Policy(log);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await CreateAsync(host, cancellationToken);
        policy.CanReadSchema = schema => schema != Owner;

        // Act
        var (status, error) = await host.AnswerAsync(HttpMethod.Get, "/Badges", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        AssertUnavailable(error);
        Assert.Contains(log.Entries, entry => entry.EventId == UnreadableEvent);
    }

    [Fact]
    public async Task PostBulk_PartUnderAGrantWithoutTheRequiredExtension_Returns503ForItAndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(new ScimTestLog());
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        policy.CanReadSchema = schema => schema != Owner;
        const string body = $$"""
            {"schemas":["{{BulkSchema}}"],
             "Operations":[{"method":"POST","path":"/Badges","bulkId":"b","data":{{StoredBadge}}}]}
            """;

        // Act
        var reply = await host.ReadAsync(HttpMethod.Post, "/Bulk", HttpStatusCode.OK, cancellationToken, body);

        // Assert
        var part = reply
            .GetProperty("Operations")[0];

        Assert.Equal(
            "503",
            part
                .GetProperty("status")
                .GetString());

        AssertUnavailable(part.GetProperty("response"));
        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task PostBadge_WithoutTheRequiredExtension_Returns400InvalidValueWithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(new ScimTestLog());
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        const string withoutExtension = """{"schemas":["urn:example:badge"],"label":"bare"}""";

        // Act
        var (status, error) = await host.AnswerAsync(HttpMethod.Post, "/Badges", cancellationToken, withoutExtension);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidValue",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("PUT", """{"schemas":["urn:example:badge"],"label":"bare"}""")]
    [InlineData("PATCH", WithdrawAfterEmptying)]
    [InlineData("PATCH", WithdrawBySchemas)]
    public async Task WriteBadge_WithdrawingTheRequiredExtension_Returns400InvalidValueWithoutEffect(
        string method,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(new ScimTestLog()), cancellationToken);
        var path = "/Badges/" + await CreateAsync(host, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.OK, cancellationToken);

        // Act
        var (status, error) = await host.AnswerAsync(new HttpMethod(method), path, cancellationToken, body);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidValue",
            error
                .GetProperty("scimType")
                .GetString());

        var after = await host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.OK, cancellationToken);
        Assert.Equal(before.GetRawText(), after.GetRawText());
    }

    [Fact]
    public async Task PatchBadge_AnotherAttributeWithoutNamingTheRequiredExtension_KeepsTheExtension()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(new ScimTestLog()), cancellationToken);
        var path = "/Badges/" + await CreateAsync(host, cancellationToken);

        // Act
        var badge = await host.ReadAsync(HttpMethod.Patch, path, HttpStatusCode.OK, cancellationToken, Body("PATCH"));

        // Assert
        Assert.Equal(
            "renamed",
            badge
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            "ada",
            badge
                .GetProperty(Owner)
                .GetProperty("owner")
                .GetString());
    }

    private static ScimProviderTestPolicy Policy(
        ScimTestLog log
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_badge],
            Log = log,
        };

        policy.ProvisionedTypes.Add("Badge");

        return policy;
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var created = await host.ReadAsync(
            HttpMethod.Post,
            "/Badges",
            HttpStatusCode.Created,
            cancellationToken,
            StoredBadge);

        return created
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The created badge has no id.");
    }

    private static string? Body(
        string method
    ) => method switch
    {
        "PUT" => StoredBadge.Replace("kept", "renamed", StringComparison.Ordinal),
        "PATCH" => """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"label","value":"renamed"}]}
            """,
        _ => null,
    };

    private static void AssertUnavailable(
        JsonElement error
    )
    {
        Assert.Equal(
            "503",
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.Equal(
            UnavailableDetail,
            error
                .GetProperty("detail")
                .GetString());
    }
}
