using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string FullUser = """
        ,"externalId":"P-1","displayName":"Alice","title":"Engineer",
        "name":{"givenName":"Alice","middleName":"M","familyName":"Smith"},
        "emails":[{"value":"a@example.test","type":"work","display":"A","primary":true},
        {"value":"h@example.test","type":"home","display":"H"}],
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"department":"Sales","costCenter":"C-7"}
        """;

    private const string Replacement = """
        {"login":"alice","name":{"first":"Alice","last":"Smith"},"display":"Changed","department":"Sales"}
        """;

    [Theory]
    [InlineData("title")]
    [InlineData("name.middleName")]
    [InlineData("emails")]
    [InlineData("emails.display")]
    [InlineData("costCenter")]
    public async Task Put_AttributeOutsideTheFormatTheChannelMayWriteButNotRead_KeepsItWithoutShowingIt(
        string unreadable
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var path = "/Users/" + await host.CreateScimUserAsync("alice", cancellationToken, FullUser);
        var before = await ReadAttributesAsync(host, path, cancellationToken);
        policy.CanReadField = (_, field) => !IsAtOrBelow(field, unreadable);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, Replacement);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Assert.Equal(
            ["department", "display", "login", "name", "personnelNumber"],
            answer
                .Body
                .EnumerateObject()
                .Select(member => member.Name)
                .Order(StringComparer.Ordinal));

        Show(policy);
        before["displayName"] = "Changed";
        AssertSame(before, await ReadAttributesAsync(host, path, cancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Put_ListElementsOfATypeTheChannelCannotRead_KeepsThemOnce(
        bool writable
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            ExtraChannels = catalog =>
            [
                new ScimChannel(
                    ScimRestTestHost.RestChannel,
                    ScimChannelKind.Rest,
                    ScimTestChannels.All,
                    [],
                    catalog
                        .ResourceTypes
                        .Select(type => writable
                            ? HomeMailsUnread(type)
                            : WorkMailsOnly(type))
                        .ToList())
                {
                    TenantId = ScimProviderTestPolicy.TenantId,
                },
            ],
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var path = "/Users/" + await host.CreateScimUserAsync("alice", cancellationToken, FullUser);
        var before = await ReadAttributesAsync(host, path, cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, Replacement);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        before["displayName"] = "Changed";
        AssertSame(before, await ReadAttributesAsync(host, path, cancellationToken));
    }

    [Fact]
    public async Task Put_ExtensionOutsideTheFormatTheChannelCannotRead_KeepsItsAttributes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy, FormatChannel);
        var path = "/Users/" + await host.CreateScimUserAsync("alice", cancellationToken, FullUser);
        var before = await ReadAttributesAsync(host, path, cancellationToken);
        policy.CanReadField = (_, field) => field is not ("department" or "costCenter");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """
            {"login":"alice","person":{"givenName":"Alicia"},
            "mails":[{"value":"b@example.test","type":"work"}],"role":"lead"}
            """);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Show(policy);
        before["name"] = new JsonObject { ["givenName"] = "Alicia" };
        before["title"] = "LEAD";
        before["emails"] = new JsonArray(
            new JsonObject
            {
                ["value"] = "b@example.test",
                ["type"] = "work",
            });

        AssertSame(before, await ReadAttributesAsync(host, path, cancellationToken));
    }

    [Fact]
    public async Task Put_StoredRecordWithAnUnreadableAttribute_KeepsTheVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var path = "/Users/" + await host.CreateScimUserAsync("alice", cancellationToken, FullUser);
        await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, Replacement);
        var first = await host.ReadScimAsync(path, cancellationToken);
        policy.CanReadField = (_, field) => !IsAtOrBelow(field, "title");

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, Replacement);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Show(policy);
        var second = await host.ReadScimAsync(path, cancellationToken);
        Assert.Equal(first.GetRawText(), second.GetRawText());
    }

    [Fact]
    public async Task Put_DefaultRuleForAnUnreadableAttributeOutsideTheFormat_KeepsTheValueAndLogsNoRuleUse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        var policy = new ScimProviderTestPolicy
        {
            Log = log,
            PutPolicy = type => type.Name == "User"
                ? new ScimPutPolicy(
                    type,
                    "v1",
                    [new ScimPutRule(type.BaseSchema.Id, "title", JsonSerializer.SerializeToElement("Staff"))])
                : null,
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var path = "/Users/" + await host.CreateScimUserAsync("alice", cancellationToken, FullUser);
        policy.CanReadField = (_, field) => field != "title";

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, Replacement);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Show(policy);
        Assert.Equal("Engineer", Text(await host.ReadScimAsync(path, cancellationToken), "title"));
        Assert.DoesNotContain(
            log.Entries,
            entry => entry.Message.Contains("PUT omission rules", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Put_FieldOfTheFormatTheChannelMayWriteButNotRead_IsRemovedWhenTheRecordOmitsIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var path = "/Users/" + await host.CreateScimUserAsync("alice", cancellationToken, FullUser);
        policy.CanReadField = (_, field) => !IsAtOrBelow(field, "displayName");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"login":"alice","department":"Sales"}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Show(policy);
        var user = await host.ReadScimAsync(path, cancellationToken);
        Assert.False(user.TryGetProperty("displayName", out _));
        Assert.Equal("Engineer", Text(user, "title"));
    }

    [Theory]
    [InlineData("members", "PUT", """{"title":"Team","members":["P-1"]}""", true)]
    [InlineData("members", "PUT", """{"title":"Team","members":[]}""", false)]
    [InlineData("members", "PUT", """{"title":"Team"}""", false)]
    [InlineData("members", "PATCH", """{"members":["P-1"]}""", true)]
    [InlineData("members", "PATCH", """{"members":null}""", false)]
    [InlineData("members.type", "PUT", """{"title":"Team","members":["P-1"]}""", true)]
    [InlineData("members.type", "PATCH", """{"members":["P-1"]}""", true)]
    public async Task ChangeOfMemberKeys_MembersTheChannelMayWriteButNotRead_KeepsTheNestedGroup(
        string unreadable,
        string method,
        string record,
        bool setsAlice
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var alice = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var (team, inner, _) = await CreateTeamAsync(host, cancellationToken);
        policy.CanReadField = (_, field) => !IsAtOrBelow(field, unreadable);

        // Act
        var answer = await host.SendAsync(new HttpMethod(method), "/groups/G-1", cancellationToken, record);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Assert.DoesNotContain(inner, answer.Text, StringComparison.Ordinal);
        Show(policy);
        string[] expected = setsAlice
            ? [alice, inner]
            : [inner];

        Assert.Equal(expected.Order(StringComparer.Ordinal), await MemberIdsAsync(host, team, cancellationToken));
    }

    [Fact]
    public async Task Put_GroupOfAFormatWithoutMemberKeys_KeepsTheMembersTheChannelCannotRead()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        var channel = new ScimRestChannelOptions(
            "hr",
            ScimRestTestHost.Channel()
                .Users,
            new ScimRestResource(
                new ScimImportMap(
                    ScimIdentityResourceTypes.Group,
                    [new ScimImportField(["title"], new ScimFilterPath(null, "displayName", null))]),
                ["code"],
                new ScimFilterPath(null, "externalId", null)));

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy, channel);
        var (team, inner, bob) = await CreateTeamAsync(host, cancellationToken);
        policy.CanReadField = (_, field) => !IsMembers(field);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/groups/G-1", cancellationToken, """{"title":"Renamed"}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Show(policy);
        Assert.Equal(
            new[] { inner, bob }.Order(StringComparer.Ordinal),
            await MemberIdsAsync(host, team, cancellationToken));
    }

    /// <summary>Creates the group G-1 with a nested group and the user bob as members.</summary>
    private static async Task<(string Team, string Inner, string Bob)> CreateTeamAsync(
        ScimRestTestHost host,
        CancellationToken cancellationToken
    )
    {
        var bob = await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);
        var inner = await CreateScimGroupAsync(host, """{"displayName":"Inner" """, cancellationToken);
        var team = await CreateScimGroupAsync(
            host,
            $$"""
            {"displayName":"Team","externalId":"G-1",
            "members":[{"value":"{{inner}}","type":"Group"},{"value":"{{bob}}","type":"User"}]
            """,
            cancellationToken);

        return (team, inner, bob);
    }

    private static async Task<string[]> MemberIdsAsync(
        ScimRestTestHost host,
        string group,
        CancellationToken cancellationToken
    )
    {
        var resource = await host.ReadScimAsync("/Groups/" + group, cancellationToken);

        return resource.TryGetProperty("members", out var members)
            ? members
                .EnumerateArray()
                .Select(member => Text(member, "value"))
                .OfType<string>()
                .Order(StringComparer.Ordinal)
                .ToArray()
            : [];
    }

    /// <summary>Reads a resource through SCIM without its metadata.</summary>
    private static async Task<JsonObject> ReadAttributesAsync(
        ScimRestTestHost host,
        string path,
        CancellationToken cancellationToken
    )
    {
        var resource = JsonObject.Create(await host.ReadScimAsync(path, cancellationToken))
            ?? throw new InvalidOperationException("The resource is no object.");

        resource.Remove("meta");

        return resource;
    }

    private static void AssertSame(
        JsonObject expected,
        JsonObject actual
    ) => Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString());

    private static bool IsAtOrBelow(
        string field,
        string path
    ) => string.Equals(field, path, StringComparison.OrdinalIgnoreCase)
        || field.StartsWith(path + ".", StringComparison.OrdinalIgnoreCase);

    private static ScimChannelResourceGrant HomeMailsUnread(
        ScimResourceTypeDefinition type
    )
    {
        var grant = ScimTestChannels.Except(type, path => path == "emails", path => path == "emails");
        if (type.Name != "User")
        {
            return grant;
        }

        const string work = "emails[type eq \"work\"]";
        var writes = grant
            .Write
            .Append(work)
            .Append("emails[type eq \"home\"]")
            .ToList();

        return new ScimChannelResourceGrant(
            type.Name,
            grant
                .Read
                .Append(work)
                .ToList(),
            writes,
            writes.ToDictionary(path => path, _ => 0, StringComparer.Ordinal));
    }
}
