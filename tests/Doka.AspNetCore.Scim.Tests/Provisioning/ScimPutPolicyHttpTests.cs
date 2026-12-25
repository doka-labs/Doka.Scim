using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimPutPolicyHttpTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const int RuleUse = 1647;

    private const string StoredUser = $$"""
        {"schemas":["{{UserSchema}}"],"userName":"full","displayName":"Shown","nickName":"Nick","title":"T",
        "active":false,"emails":[{"value":"a@example.com"}]}
        """;

    [Fact]
    public async Task PutUser_OmissionUnderAPreservationRule_KeepsOnlyTheNamedAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Rules("client-a-v1", new ScimPutRule(UserSchema, "displayName"));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);

        // Act
        var answer = await ReplaceAsync(host, user, "", cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("\"Shown\"", Raw(answer, "displayName"));
        Assert.Equal("\"Shown\"", Raw(after, "displayName"));
        Assert.All((string[])["nickName", "title", "active", "emails"], member => Assert.Null(Raw(after, member)));
    }

    [Theory]
    [InlineData("displayName", null, "null")]
    [InlineData("displayName", "\"Preset\"", "null")]
    [InlineData("emails", null, "[]")]
    [InlineData("emails", """[{"value":"preset@example.com"}]""", "[]")]
    public async Task PutUser_ExplicitClearingUnderARule_RemovesTheStoredValue(
        string attribute,
        string? defaultValue,
        string cleared
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Rules("client-a-v1", new ScimPutRule(UserSchema, attribute, Default(defaultValue)));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);

        // Act
        await ReplaceAsync(host, user, $""","{attribute}":{cleared}""", cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Null(Raw(after, attribute));
    }

    [Theory]
    [InlineData("title", "\"Staff\"", "", "\"Staff\"")]
    [InlineData("title", "\"Staff\"", ""","title":"Lead" """, "\"Lead\"")]
    [InlineData("active", "true", "", "true")]
    [InlineData("active", "true", ""","active":false""", "false")]
    public async Task PutUser_AttributeUnderADefault_StoresTheDefaultOnlyWhenTheBodyOmitsIt(
        string attribute,
        string defaultValue,
        string members,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Rules("client-a-v1", new ScimPutRule(UserSchema, attribute, Default(defaultValue)));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);

        // Act
        await ReplaceAsync(host, user, members, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(expected, Raw(after, attribute));
    }

    [Fact]
    public async Task PutUser_RulesReplacedAfterAnAcceptedWrite_ChangeStoredResourcesOnlyWithTheNextWrite()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Rules("client-a-v1", new ScimPutRule(UserSchema, "title", Default("\"Staff\"")));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);
        await ReplaceAsync(host, user, "", cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        policy.PutPolicy = type => type.Name == "User"
            ? new ScimPutPolicy(type, "client-a-v2", [new ScimPutRule(UserSchema, "title", Default("\"Crew\""))])
            : null;

        var (untouchedStatus, untouched) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);
        var untouchedJournal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        await ReplaceAsync(host, user, "", cancellationToken);
        var (writtenStatus, written) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, untouchedStatus);
        Assert.Equal(HttpStatusCode.OK, writtenStatus);
        Assert.Equal("\"Staff\"", Raw(untouched, "title"));
        Assert.Equal(journal, untouchedJournal);
        Assert.Equal("\"Crew\"", Raw(written, "title"));
    }

    [Fact]
    public async Task PutUser_ClientWithoutRulesAfterAClientWithRules_RemovesWhatTheBodyOmits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Rules("client-a-v1", new ScimPutRule(UserSchema, "displayName"));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);
        await ReplaceAsync(host, user, ""","nickName":"Nick" """, cancellationToken);

        // Act
        policy.PutPolicy = null;
        await ReplaceAsync(host, user, "", cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Null(Raw(after, "displayName"));
        Assert.Null(Raw(after, "nickName"));
    }

    [Fact]
    public async Task PutUser_DefaultForAnAttributeTheClientMayNotWrite_Returns403WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Rules("client-a-v1", new ScimPutRule(UserSchema, "title", Default("\"Staff\"")));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, "/Users/" + user, HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        policy.CanWriteField = (_, field) => field != "title";

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + user,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"full","displayName":"Shown","nickName":"Nick","active":"""
            + """false,"emails":[{"value":"a@example.com"}]}""");

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, errorStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("\"403\"", Raw(error, "status"));
        Assert.Null(Raw(error, "scimType"));
        Assert.Equal("\"Attribute write denied.\"", Raw(error, "detail"));
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task PutUser_PreservationRuleForAnAttributeTheClientMayNotWrite_KeepsTheStoredValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Rules("client-a-v1", new ScimPutRule(UserSchema, "title"));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);
        policy.CanWriteField = (_, field) => field != "title";

        // Act
        await ReplaceAsync(host, user, ""","displayName":"Renamed" """, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("\"T\"", Raw(after, "title"));
        Assert.Equal("\"Renamed\"", Raw(after, "displayName"));
    }

    [Fact]
    public async Task PutUser_RulesSupplyValues_LogsTheGenerationAndAttributeNamesWithoutValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = Rules(
            "client-a-v1",
            log,
            new ScimPutRule(UserSchema, "displayName"),
            new ScimPutRule(UserSchema, "title", Default("\"Staff\"")),
            new ScimPutRule(UserSchema, "nickName"));

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);

        // Act
        await ReplaceAsync(host, user, ""","nickName":"Supplied" """, cancellationToken);

        // Assert
        var entry = Assert.Single(log.Entries, entry => entry.EventId == RuleUse);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(
            $"A replacement of User {user} in tenant {ScimProviderTestPolicy.TenantId} "
            + $"source {ScimProviderTestPolicy.SourceId} by actor client applied PUT omission rules "
            + "of generation client-a-v1 to [displayName,title].",
            entry.Message);
    }

    [Theory]
    [InlineData("PUT", ""","displayName":"Supplied","title":"Supplied" """)]
    [InlineData("PUT", ""","displayName":null,"title":null""")]
    [InlineData("PATCH", "")]
    public async Task SendUser_NoRuleSuppliesACommittedValue_LogsNoRuleUse(
        string method,
        string members
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = Rules(
            "client-a-v1",
            log,
            new ScimPutRule(UserSchema, "displayName"),
            new ScimPutRule(UserSchema, "title", Default("\"Staff\"")));

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);
        var body = method == "PATCH"
            ? """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"remove","path":"nickName"}]}"""
            : $$"""{"schemas":["{{UserSchema}}"],"userName":"full"{{members}}}""";

        // Act
        using var response = await host.SendAsync(new HttpMethod(method), "/Users/" + user, cancellationToken, body);

        // Assert
        Assert.Equal(200, (int)response.StatusCode);
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == RuleUse);
    }

    [Fact]
    public async Task SendUser_RequestIsRefused_LogsNoRuleUse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = Rules(
            "client-a-v1",
            log,
            new ScimPutRule(UserSchema, "displayName"),
            new ScimPutRule(UserSchema, "title", Default("\"Staff\"")));

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);
        const string body = $$"""{"schemas":["{{UserSchema}}"],"userName":"full","displayName":7}""";

        // Act
        using var response = await host.SendAsync(HttpMethod.Put, "/Users/" + user, cancellationToken, body);

        // Assert
        Assert.Equal(400, (int)response.StatusCode);
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == RuleUse);
    }

    [Fact]
    public async Task PutUser_DefaultTheClientMayNotWrite_LogsNoRuleUse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = Rules("client-a-v1", log, new ScimPutRule(UserSchema, "title", Default("\"Staff\"")));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = await CreateAsync(host, cancellationToken);
        policy.CanWriteField = (_, field) => field != "title";

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Put,
            "/Users/" + user,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"full"}""");

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(log.Entries, entry => entry.EventId == RuleUse);
    }

    private static ScimProviderTestPolicy Rules(
        string generation,
        params ScimPutRule[] rules
    ) => Rules(generation, null, rules);

    private static ScimProviderTestPolicy Rules(
        string generation,
        ScimTestLog? log,
        params ScimPutRule[] rules
    ) => new()
    {
        Log = log,
        PutPolicy = type => type.Name == "User"
            ? new ScimPutPolicy(type, generation, rules)
            : null,
    };

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var user = await host.ReadAsync(
            HttpMethod.Post,
            "/Users",
            HttpStatusCode.Created,
            cancellationToken,
            StoredUser);

        return Assert.IsType<string>(
            user
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private static Task<JsonElement> ReplaceAsync(
        ScimProviderTestHost host,
        string user,
        string members,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Put,
        "/Users/" + user,
        HttpStatusCode.OK,
        cancellationToken,
        $$"""{"schemas":["{{UserSchema}}"],"userName":"full"{{members}}}""");

    private static JsonElement? Default(
        string? json
    )
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }

    private static string? Raw(
        JsonElement resource,
        string member
    ) => resource.TryGetProperty(member, out var value)
        ? value.GetRawText()
        : null;
}
