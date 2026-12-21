namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string SynchronousUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"synchronous"}
        """;

    private const string SynchronousBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST","path":"/Users",
        "bulkId":"new",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bulk-synchronous"}}]}
        """;

    private const string DisabledPasswordUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"disabled","password":"synthetic"}
        """;

    private const string DisabledPasswordBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST","path":"/Users",
        "bulkId":"blocked",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"blocked","password":"synthetic"}}]}
        """;

    private const string DeactivatePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"active",
        "value":false}]}
        """;

    [Fact]
    public async Task PostUser_AsyncPreferenceOnASynchronousConnection_CreatesWithoutApplyingThePreference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(SynchronousUser)
            {
                Async = true,
                Actor = "synchronous",
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False(created.Headers.Contains("Preference-Applied"));
        Assert.False(created.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PostBulk_AsyncPreferenceOnASynchronousConnection_RunsTheOperationsSynchronously()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var bulk = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(SynchronousBulk)
            {
                Async = true,
                Actor = "synchronous",
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        Assert.False(bulk.Headers.Contains("Preference-Applied"));
        using var operations = JsonDocument.Parse(await bulk.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            "201",
            operations
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task PostUser_PasswordWithoutThePasswordCapability_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var password = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(DisabledPasswordUser)
            {
                Async = true,
                Actor = "password-disabled",
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, password.StatusCode);
    }

    [Fact]
    public async Task PostBulk_PasswordWithoutThePasswordCapability_ReturnsA501PartWithoutATransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var forbiddenPart = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(DisabledPasswordBulk)
            {
                Async = true,
                Actor = "password-disabled",
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, forbiddenPart.StatusCode);
        using var failed = JsonDocument.Parse(await forbiddenPart.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            "501",
            failed
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());

        Assert.False(forbiddenPart.Headers.Contains("Set-Txn"));
    }

    [Theory]
    [InlineData("Users", SynchronousUser, "synchronous")]
    [InlineData("Bulk", SynchronousBulk, "synchronous")]
    [InlineData("Users", DisabledPasswordUser, "password-disabled")]
    [InlineData("Bulk", DisabledPasswordBulk, "password-disabled")]
    public async Task PostWithAsyncPreference_ConnectionWithoutAsyncOrCapability_StoresNoAsyncOperation(
        string target,
        string body,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            target,
            new AsyncSend(body)
            {
                Async = true,
                Actor = actor,
            },
            cancellationToken);

        // Assert
        await using var scope = App.Services.CreateAsyncScope();
        Assert.Empty(
            await scope
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimAsyncOperation>()
                .ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task PatchUser_AsyncPreference_Returns202()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateWorkerUserAsync(cancellationToken);

        // Act
        using var pending = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeactivatePatch) { Async = true },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
    }

    [Fact]
    public async Task GetUser_PatchAcceptedButNotYetRun_ReturnsTheUnchangedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateWorkerUserAsync(cancellationToken);
        using var accepted = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeactivatePatch) { Async = true },
            cancellationToken);

        // Act
        using var before = await SendAsync(HttpMethod.Get, target, cancellationToken);

        // Assert
        Assert.True(
            (await ReadAsync(before, cancellationToken))
            .GetProperty("active")
            .GetBoolean());
    }

    [Fact]
    public async Task Worker_AcceptedPatchWhoseResponseWasDiscarded_AppliesThePatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateWorkerUserAsync(cancellationToken);
        using var accepted = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeactivatePatch) { Async = true },
            cancellationToken);

        // Act
        _authority.CanRun = true;

        // Assert
        await AssertEventuallyInactiveAsync(target, cancellationToken);
    }

    private async Task<string> CreateWorkerUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"worker","active":true}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return "Users/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();
    }

    /// <summary>Polls the user until the worker has deactivated it.</summary>
    private async Task AssertEventuallyInactiveAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            using var current = await SendAsync(HttpMethod.Get, target, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, current.StatusCode);
            if (!(await ReadAsync(current, cancellationToken))
                .GetProperty("active")
                .GetBoolean())
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(30), cancellationToken);
        }
    }
}
