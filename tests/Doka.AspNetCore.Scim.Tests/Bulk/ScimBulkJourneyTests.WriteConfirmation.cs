namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string IndependentCreate = """
        {"method":"POST","path":"/Users","bulkId":"other",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"independent"}}
        """;

    private static readonly string[] s_staleThenCreated = ["412", "201"];
    private static readonly string[] s_patchOpSchema = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];

    [Fact]
    public async Task PostBulk_PatchWithTheCreatedVersion_Returns200WithANewVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var first = await ArrangeInitialUserAsync(host, cancellationToken);
        var stale = Assert.IsType<string>(Text(first, "version"), exactMatch: false);

        // Act
        using var updated = await host.PostAsync(
            JsonSerializer.Serialize(FieldPatch(UserPath(first), stale, "nickName", "changed")),
            cancellationToken);

        var update = updated.Operations[0];

        // Assert
        Assert.Equal(HttpStatusCode.OK, updated.Status);
        Assert.Equal("200", Text(update, "status"));
        Assert.NotEqual(stale, Assert.IsType<string>(Text(update, "version"), exactMatch: false));
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task PostBulk_MutationWithAStaleVersion_Returns412AndRunsTheIndependentCreate(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var first = await ArrangeInitialUserAsync(host, cancellationToken);
        var stale = Assert.IsType<string>(Text(first, "version"), exactMatch: false);
        await ArrangeNickNameAsync(host, first, cancellationToken);

        // Act
        using var mixed = await host.PostAsync(
            JsonSerializer.Serialize(Mutation(method, UserPath(first), stale)) + "," + IndependentCreate,
            cancellationToken);

        var results = mixed.Operations;
        var initialKept = await UserExistsAsync(host, "initial", cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, mixed.Status);
        Assert.Equal("412", Text(results[0], "status"));
        Assert.Equal(Text(first, "location"), Text(results[0], "location"));
        Assert.Equal(
            "412",
            Text(
                results[0]
                    .GetProperty("response"),
                "status"));

        Assert.Equal("201", Text(results[1], "status"));
        Assert.True(initialKept);
        Assert.Equal(3, journal);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task PostBulk_ReplacementWithTheCurrentVersion_RenamesTheUser(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var first = await ArrangeInitialUserAsync(host, cancellationToken);
        var current = await ArrangeNickNameAsync(host, first, cancellationToken);
        await ArrangeStaleMutationAsync(host, method, first, cancellationToken);

        // Act
        using var accepted = await host.PostAsync(
            JsonSerializer.Serialize(Mutation(method, UserPath(first), current)),
            cancellationToken);

        var part = accepted.Operations[0];
        var initialKept = await UserExistsAsync(host, "initial", cancellationToken);
        var finalStored = await UserExistsAsync(host, "final", cancellationToken);
        var independentStored = await UserExistsAsync(host, "independent", cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.Status);
        Assert.Equal("200", Text(part, "status"));
        Assert.Equal(Text(first, "location"), Text(part, "location"));
        Assert.False(initialKept);
        Assert.True(finalStored);
        Assert.True(independentStored);
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_DeleteWithTheCurrentVersion_RemovesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var first = await ArrangeInitialUserAsync(host, cancellationToken);
        var current = await ArrangeNickNameAsync(host, first, cancellationToken);
        await ArrangeStaleMutationAsync(host, "DELETE", first, cancellationToken);

        // Act
        using var accepted = await host.PostAsync(
            JsonSerializer.Serialize(Mutation("DELETE", UserPath(first), current)),
            cancellationToken);

        var part = accepted.Operations[0];
        var initialKept = await UserExistsAsync(host, "initial", cancellationToken);
        var finalStored = await UserExistsAsync(host, "final", cancellationToken);
        var independentStored = await UserExistsAsync(host, "independent", cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.Status);
        Assert.Equal("204", Text(part, "status"));
        Assert.Equal(Text(first, "location"), Text(part, "location"));
        Assert.False(initialKept);
        Assert.False(finalStored);
        Assert.True(independentStored);
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_PatchUnderALogicalWriteIdentity_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var update = await ArrangeConfirmedPatchAsync(host, cancellationToken);
        host.Isolation.LogicalWrite = new ScimLogicalWriteIdentity("bulk-message", "client", "rights");

        // Act
        using var first = await host.PostAsync(update, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal("200", Text(first.Operations[0], "status"));
    }

    [Fact]
    public async Task PostBulk_RepeatedLogicalWrite_ReturnsTheOriginalOperationResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var update = await ArrangeConfirmedPatchAsync(host, cancellationToken);
        host.Isolation.LogicalWrite = new ScimLogicalWriteIdentity("bulk-message", "client", "rights");
        using var first = await host.ArrangeStatusesAsync(update, s_updatedOnce, cancellationToken);

        // Act
        using var replay = await host.PostAsync(update, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(
            first
                .RootElement
                .GetProperty("Operations")[0]
                .GetRawText(),
            replay
                .Operations[0]
                .GetRawText());
    }

    [Fact]
    public async Task PostBulk_LogicalWriteMovedBehindAnotherOperation_Returns412WithoutReapplyingThePatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var update = await ArrangeConfirmedPatchAsync(host, cancellationToken);
        host.Isolation.LogicalWrite = new ScimLogicalWriteIdentity("bulk-message", "client", "rights");
        using var first = await host.ArrangeStatusesAsync(update, s_updatedOnce, cancellationToken);
        using var replay = await host.ArrangeAsync(update, cancellationToken);

        // Act
        using var moved = await host.PostAsync(
            JsonSerializer.Serialize(
                new
                {
                    method = "DELETE",
                    path = "/Users/missing",
                })
            + ","
            + update,
            cancellationToken);

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, moved.Status);
        Assert.Equal("412", Text(moved.Operations[1], "status"));
        Assert.Equal(2, journal);
    }

    private static string UserPath(
        JsonElement created
    ) => "/Users/" + ResourceId(created);

    private static async Task<JsonElement> ArrangeInitialUserAsync(
        BulkHost host,
        CancellationToken cancellationToken
    )
    {
        using var created = await host.ArrangeAsync(
            """
            {"method":"POST","path":"/Users","bulkId":"one",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"initial"}}
            """,
            cancellationToken);

        return created
            .RootElement
            .GetProperty("Operations")[0]
            .Clone();
    }

    private static async Task<string> ArrangeNickNameAsync(
        BulkHost host,
        JsonElement first,
        CancellationToken cancellationToken
    )
    {
        var stale = Assert.IsType<string>(Text(first, "version"), exactMatch: false);
        using var updated = await host.ArrangeStatusesAsync(
            JsonSerializer.Serialize(FieldPatch(UserPath(first), stale, "nickName", "changed")),
            s_updatedOnce,
            cancellationToken);

        var current = Assert.IsType<string>(
            Text(
                updated
                    .RootElement
                    .GetProperty("Operations")[0],
                "version"),
            exactMatch: false);

        return current != stale
            ? current
            : throw new InvalidOperationException("The arranged patch kept the version of the created user.");
    }

    private static async Task ArrangeStaleMutationAsync(
        BulkHost host,
        string method,
        JsonElement first,
        CancellationToken cancellationToken
    )
    {
        using var mixed = await host.ArrangeStatusesAsync(
            JsonSerializer.Serialize(
                Mutation(method, UserPath(first), Assert.IsType<string>(Text(first, "version"), exactMatch: false)))
            + ","
            + IndependentCreate,
            s_staleThenCreated,
            cancellationToken);
    }

    private static async Task<string> ArrangeConfirmedPatchAsync(
        BulkHost host,
        CancellationToken cancellationToken
    )
    {
        using var created = await host.ArrangeAsync(
            JsonSerializer.Serialize(
                new
                {
                    method = "POST",
                    path = "/Users",
                    bulkId = "new",
                    data = new
                    {
                        schemas = new[] { ScimIdentitySchemas.User.Id },
                        userName = "bulk-confirm",
                    },
                }),
            cancellationToken);

        var operation = created
            .RootElement
            .GetProperty("Operations")[0];

        return JsonSerializer.Serialize(
            new
            {
                method = "PATCH",
                path = "/Users/" + ResourceId(operation),
                version = Text(operation, "version"),
                data = new
                {
                    schemas = s_patchOpSchema,
                    Operations = new[]
                    {
                        new
                        {
                            op = "replace",
                            path = "nickName",
                            value = "new",
                        },
                    },
                },
            });
    }

    private static object FieldPatch(
        string path,
        string version,
        string field,
        string value
    ) => new
    {
        method = "PATCH",
        path,
        version,
        data = new
        {
            schemas = s_patchSchemas,
            Operations = new[]
            {
                new
                {
                    op = "replace",
                    path = field,
                    value,
                },
            },
        },
    };

    private static object Mutation(
        string method,
        string path,
        string version
    ) => method switch
    {
        "DELETE" => new
        {
            method,
            path,
            version,
        },
        "PATCH" => FieldPatch(path, version, "userName", "final"),
        _ => new
        {
            method,
            path,
            version,
            data = new
            {
                schemas = new[] { ScimIdentitySchemas.User.Id },
                userName = "final",
            },
        },
    };

    private static Task<bool> UserExistsAsync(
        BulkHost host,
        string userName,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        (db, callbackCancellationToken) => db
            .Set<ScimUser>()
            .AnyAsync(user => user.UserName == userName, callbackCancellationToken),
        cancellationToken);
}
