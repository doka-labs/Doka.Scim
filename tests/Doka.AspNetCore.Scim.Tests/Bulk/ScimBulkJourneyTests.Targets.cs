namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string StaffCreate = """
        {"method":"POST","path":"/v2/Staff","bulkId":"new",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"worker"}}
        """;

    private const string CreateThenPut = """
        {"method":"POST","path":"/Users","bulkId":"Local-A",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"initial"}},
        {"method":"PUT","path":"/Users/bulkId:Local-A","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
        "userName":"replacement"}}
        """;

    private static readonly string[] s_notFoundTwice = ["404", "404"];

    [Fact]
    public async Task PostBulk_CreateUnderAVersionedMount_LocatesTheRegisteredCollection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartStaffHostAsync(cancellationToken);

        // Act
        using var created = await host.PostAsync(StaffCreate, cancellationToken);
        var first = created.Operations[0];

        // Assert
        Assert.Equal(HttpStatusCode.OK, created.Status);
        Assert.Equal("201", Text(first, "status"));
        Assert.Equal("https://bulk.example/scim/v2/v2/Staff/" + ResourceId(first), Text(first, "location"));
    }

    [Fact]
    public async Task PostBulk_DeleteThroughAnotherVersionOrResourceType_Returns404ForEachOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartStaffHostAsync(cancellationToken);
        using var created = await host.ArrangeAsync(StaffCreate, cancellationToken);
        var id = ResourceId(
            created
                .RootElement
                .GetProperty("Operations")[0]);

        // Act
        using var refused = await host.PostAsync(ForeignStaffDeletes(id), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, refused.Status);
        Assert.All(
            refused.Operations.EnumerateArray(),
            op =>
            {
                Assert.Equal("404", Text(op, "status"));
                Assert.Equal("404", Text(op.GetProperty("response"), "status"));
            });
    }

    [Fact]
    public async Task GetStaff_AfterRefusedBulkDeletes_ReturnsTheCreatedUserAtItsBulkVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartStaffHostAsync(cancellationToken);
        using var created = await host.ArrangeAsync(StaffCreate, cancellationToken);
        var first = created
            .RootElement
            .GetProperty("Operations")[0];

        var id = ResourceId(first);
        using var refused = await host.ArrangeStatusesAsync(
            ForeignStaffDeletes(id),
            s_notFoundTwice,
            cancellationToken);

        // Act
        using var body = await host.GetJsonAsync("v2/Staff/" + id, cancellationToken);

        // Assert
        Assert.Equal("worker", Text(body.RootElement, "userName"));
        Assert.Equal(Text(first, "version"), Text(body.RootElement.GetProperty("meta"), "version"));
    }

    [Fact]
    public async Task PostBulk_DeleteUnderAVersionedMount_Returns204()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartStaffHostAsync(cancellationToken);
        using var created = await host.ArrangeAsync(StaffCreate, cancellationToken);
        var id = ResourceId(
            created
                .RootElement
                .GetProperty("Operations")[0]);

        using var refused = await host.ArrangeStatusesAsync(
            ForeignStaffDeletes(id),
            s_notFoundTwice,
            cancellationToken);

        await host.ArrangeGetAsync("v2/Staff/" + id, cancellationToken);

        // Act
        using var deleted = await host.PostAsync(
            $$"""{"method":"DELETE","path":"/v2/Staff/{{id}}"}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, deleted.Status);
        Assert.Equal("204", Text(deleted.Operations[0], "status"));
    }

    [Fact]
    public async Task PostBulk_PutOnTheBulkIdOfAnEarlierCreate_ReplacesTheCreatedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var created = await host.PostAsync(CreateThenPut, cancellationToken);
        var operations = created.Operations;
        var location = "https://bulk.example/scim/Users/" + ResourceId(operations[0]);
        var stored = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<ScimUser>()
                .Select(user => user.UserName)
                .SingleAsync(callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, created.Status);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:BulkResponse",
            Assert
                .Single(
                    created
                        .Root
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal("Local-A", Text(operations[0], "bulkId"));
        Assert.Equal("201", Text(operations[0], "status"));
        Assert.Equal("200", Text(operations[1], "status"));
        Assert.All(operations.EnumerateArray(), op => Assert.Equal(location, Text(op, "location")));
        Assert.Equal(
            "replacement",
            Text(
                operations[1]
                    .GetProperty("response"),
                "userName"));

        Assert.Equal("replacement", stored);
    }

    [Fact]
    public async Task PostBulk_DeleteAfterAMissingTarget_Returns404ThenDeletesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var created = await host.ArrangeAsync(CreateThenPut, cancellationToken);
        var id = ResourceId(
            created
                .RootElement
                .GetProperty("Operations")[0]);

        var location = "https://bulk.example/scim/Users/" + id;

        // Act
        using var deleted = await host.PostAsync(
            JsonSerializer.Serialize(
                new
                {
                    method = "DELETE",
                    path = "/Users/missing",
                })
            + ","
            + JsonSerializer.Serialize(
                new
                {
                    method = "DELETE",
                    path = "/Users/" + id,
                }),
            cancellationToken);

        var results = deleted.Operations;
        var failure = results[0]
            .GetProperty("response");

        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, deleted.Status);
        Assert.Equal("404", Text(results[0], "status"));
        Assert.Equal("https://bulk.example/scim/Users/missing", Text(results[0], "location"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    failure
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal("404", Text(failure, "status"));
        Assert.Equal("204", Text(results[1], "status"));
        Assert.Equal(location, Text(results[1], "location"));
        Assert.False(
            results[1]
                .TryGetProperty("response", out _));

        Assert.False(anyUsers);
        Assert.Equal(3, journal);
    }

    [Fact]
    public async Task PostBulk_GroupOutsideTheGrant_CommitsTheUserAndReturns404ForTheGroup()
    {
        // Arrange
        const string payload = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"a",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice",
            "displayName":"local-only"}},
            {"method":"POST","path":"/Groups","bulkId":"b",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"test",
            "members":[{"value":"bulkId:a"}]}}]}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", payload, cancellationToken);
        var results = reply.Operations;
        var users = await host.CountAsync<ScimUser>(cancellationToken);
        var groups = await host.CountAsync<ScimGroup>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal("201", Text(results[0], "status"));
        Assert.False(
            results[0]
                .GetProperty("response")
                .TryGetProperty("displayName", out _));

        Assert.Equal(
            "404",
            Text(
                results[1]
                    .GetProperty("response"),
                "status"));

        Assert.Equal(1, users);
        Assert.Equal(0, groups);
    }

    private static Task<BulkHost> StartStaffHostAsync(
        CancellationToken cancellationToken
    ) => BulkHost.StartAsync(
        "/scim/v2",
        [
            new ScimResourceTypeDefinition("User", "/v2/Staff", ScimIdentitySchemas.User),
            new ScimResourceTypeDefinition("Employee", "/Staff", ScimIdentitySchemas.User),
        ],
        cancellationToken);

    private static string ForeignStaffDeletes(
        string id
    ) => $$"""
        {"method":"DELETE","path":"/v1/Staff/{{id}}"},
        {"method":"DELETE","path":"/Staff/{{id}}"}
        """;
}
