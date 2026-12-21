using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string StaleSelfDelete = """{"method":"DELETE","path":"/Groups/bulkId:self","version":"\"stale\""}""";

    [Fact]
    public async Task PostBulk_StaleDeleteBeforeTheSelfMemberCreate_Returns412AndKeepsTheCreatedGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;
        var create = SelfMemberCreate();

        // Act
        using var result = await host.PostAsync(StaleSelfDelete + "," + create.ToJsonString(), cancellationToken);
        var parts = result.Operations;
        var id = ResourceId(parts[1]);
        var records = await host.CountAsync<ScimResourceRecord>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var current = await host.GetResourceAsync(s_owner, ScimIdentityResourceTypes.Group, id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("412", Text(parts[0], "status"));
        Assert.Equal("201", Text(parts[1], "status"));
        Assert.Equal(1, records);
        Assert.Equal(1, journal);
        Assert.NotNull(current);
        Assert.Equal(
            id,
            Assert
                .Single(
                    current
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());

        Assert.Equal(Text(parts[1], "location"), Text(parts[0], "location"));
    }

    [Fact]
    public async Task PostBulk_VersionOnTheSelfMemberCreate_Returns400ForBothOperationsWithoutWriting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;
        var create = SelfMemberCreate();
        create["version"] = "\"unexpected\"";

        // Act
        using var result = await host.PostAsync(StaleSelfDelete + "," + create.ToJsonString(), cancellationToken);
        var parts = result.Operations;
        var records = await host.CountAsync<ScimResourceRecord>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("400", Text(parts[0], "status"));
        Assert.Equal("400", Text(parts[1], "status"));
        Assert.Equal(0, records);
        Assert.Equal(0, journal);
    }

    [Fact]
    public async Task PostBulk_ReciprocalManagersWithCollidingUserNames_RollsBackTheComponent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var result = await host.PostAsync(
            ManagedUser("a", "b", "Alice") + "," + ManagedUser("b", "a", "ALICE"),
            cancellationToken);

        var operations = result.Operations;
        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);
        var anyReservations = await host.AnyAsync<ScimIdentityReservation>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.All(operations.EnumerateArray(), op => Assert.Equal("409", Text(op, "status")));
        Assert.False(
            operations[0]
                .GetProperty("response")
                .TryGetProperty("scimType", out _));

        Assert.Equal(
            "uniqueness",
            Text(
                operations[1]
                    .GetProperty("response"),
                "scimType"));

        Assert.False(anyUsers);
        Assert.False(anyJournal);
        Assert.False(anyReservations);
    }

    [Fact]
    public async Task PostBulk_IndependentCreateBeforeASelfReferencingGroup_ResolvesTheSelfMember()
    {
        // Arrange
        const string operations = """
            {"method":"POST","path":"/Users","bulkId":"one",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Alice"}},
            {"method":"POST","path":"/Groups","bulkId":"group",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"team",
            "members":[{"value":"bulkId:group","type":"Group"}]}}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;

        // Act
        using var result = await host.PostAsync(operations, cancellationToken);
        var ops = result.Operations;
        var stored = ops[1]
            .GetProperty("response");

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.All(ops.EnumerateArray(), op => Assert.Equal("201", Text(op, "status")));
        Assert.Equal(
            Text(stored, "id"),
            Text(
                stored
                    .GetProperty("members")[0],
                "value"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostBulk_GroupAndUserReferencingEachOther_CreatesTheMembershipInEitherOrder(
        bool groupFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;

        // Act
        using var result = await host.PostAsync(GroupWithUser(groupFirst), cancellationToken);
        var ops = result.Operations;
        var groupBody = ops[groupFirst
                ? 0
                : 1]
            .GetProperty("response");

        var userBody = ops[groupFirst
                ? 1
                : 0]
            .GetProperty("response");

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.All(ops.EnumerateArray(), op => Assert.Equal("201", Text(op, "status")));
        Assert.Equal(
            Text(userBody, "id"),
            Text(
                groupBody
                    .GetProperty("members")[0],
                "value"));

        Assert.False(userBody.TryGetProperty("groups", out var initialGroups) && initialGroups.GetArrayLength() > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetUser_AfterBulkCreatedItsGroupInEitherOrder_ListsTheGroup(
        bool groupFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;
        using var result = await host.ArrangeAsync(GroupWithUser(groupFirst), cancellationToken);
        var ops = result.RootElement.GetProperty("Operations");
        var groupId = ResourceId(
            ops[groupFirst
                ? 0
                : 1]);

        var userId = ResourceId(
            ops[groupFirst
                ? 1
                : 0]);

        // Act
        using var read = await host.Client.GetAsync("Users/" + userId, cancellationToken);
        using var current = JsonDocument.Parse(await read.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(
            groupId,
            Assert
                .Single(
                    current
                        .RootElement
                        .GetProperty("groups")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task GetUser_AfterBulkNamedItsManagerByTheBulkIdOfALaterCreate_ReturnsTheIssuedManagerId()
    {
        // Arrange
        const string operations = """
            {"method":"POST","path":"/Users","bulkId":"employee",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"Alice",
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"bulkId:boss"}}}},
            {"method":"POST","path":"/Users","bulkId":"boss",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Bob"}}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var result = await host.ArrangeStatusesAsync(operations, s_createdTwice, cancellationToken);
        var ops = result.RootElement.GetProperty("Operations");
        var employee = ResourceId(ops[0]);
        var boss = ResourceId(ops[1]);

        // Act
        using var read = await host.GetJsonAsync("Users/" + employee, cancellationToken);

        // Assert
        Assert.Equal(
            boss,
            read
                .RootElement
                .GetProperty(s_enterprise)
                .GetProperty("manager")
                .GetProperty("value")
                .GetString());
    }

    private static JsonObject SelfMemberCreate() => new()
    {
        ["method"] = "POST",
        ["path"] = "/Groups",
        ["bulkId"] = "self",
        ["data"] = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
            ["displayName"] = "Circular",
            ["members"] = new JsonArray(
                new JsonObject
                {
                    ["value"] = "bulkId:self",
                    ["type"] = "Group",
                }),
        },
    };

    private static string ManagedUser(
        string id,
        string manager,
        string name
    ) => """{"method":"POST","path":"/Users","bulkId":"""
        + JsonSerializer.Serialize(id)
        + ""","data":{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User","urn:ietf:params:scim:schemas:extension:enterprise:2."""
        + """0:User"],"userName":"""
        + JsonSerializer.Serialize(name)
        + ""","urn:ietf:params:scim:schemas:extension:ENTERPRISE:2.0:User":{"manager":{"$ref":"bulkId:unknown"}}"""
        + ""","urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"manager":{"value":"""
        + JsonSerializer.Serialize("bulkId:" + manager)
        + "}}}}";

    private static string GroupWithUser(
        bool groupFirst
    )
    {
        const string group = """{"method":"POST","path":"/Groups","bulkId":"g","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"team","members":["""
            + """{"value":"bulkId:u","type":"User"}]}}""";

        const string user = """{"method":"POST","path":"/Users","bulkId":"u","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Alice","groups":["""
            + """{"value":"bulkId:g"}]}}""";

        return groupFirst
            ? group + "," + user
            : user + "," + group;
    }
}
