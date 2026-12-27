using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Patch_RetryAfterALaterChange_Returns200WithTheCurrentRecordAndKeepsTheLaterChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename, null, "\"k-1\"");
        await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, """{"display":"Later"}""");

        // Act
        var retry = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename, null, "\"k-1\"");

        // Assert
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, retry.Status);
        Assert.Equal("Later", Text(retry.Body, "display"));
        Assert.Equal((read.Text, read.EntityTag), (retry.Text, retry.EntityTag));
    }

    [Fact]
    public async Task Put_RetryOfACreation_Returns201AndKeepsALaterChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Put, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");
        await host.SendAsync(HttpMethod.Patch, "/users/P-9", cancellationToken, Rename);

        // Act
        var retry = await host.SendAsync(HttpMethod.Put, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal(ScimProviderTestHost.BasePath + "/hr/users/P-9", retry.Location);
        Assert.Equal("Renamed", Text(retry.Body, "display"));
        Assert.Null(retry.EntityTag);
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Delete_RetryOfADeletion_Returns204InsteadOf404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.SendAsync(HttpMethod.Delete, "/users/P-1", cancellationToken, idempotencyKey: "\"k-1\"");

        // Act
        var retry = await host.SendAsync(HttpMethod.Delete, "/users/P-1", cancellationToken, idempotencyKey: "\"k-1\"");

        // Assert
        Assert.Equal((HttpStatusCode.NoContent, string.Empty), (retry.Status, retry.Text));
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Delete_RetryAfterTheKeyWasCreatedAgain_Returns204AndKeepsTheNewUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.SendAsync(HttpMethod.Delete, "/users/P-1", cancellationToken, idempotencyKey: "\"k-1\"");
        await host.CreateScimUserAsync("alicia", cancellationToken, AliceUser);

        // Act
        var retry = await host.SendAsync(HttpMethod.Delete, "/users/P-1", cancellationToken, idempotencyKey: "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, retry.Status);
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Theory]
    [InlineData("PUT", "/users/P-1")]
    [InlineData("PATCH", "/users/P-1")]
    [InlineData("DELETE", "/users/P-1")]
    public async Task Write_MalformedIdempotencyKey_Returns400AndKeepsTheUser(
        string method,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(
            new HttpMethod(method),
            path,
            cancellationToken,
            method == "DELETE"
                ? null
                : """{"login":"mallory"}""",
            null,
            "k-1");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal("idempotency-key-malformed", Text(answer.Body, "code"));
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal("alice", Text(read.Body, "login"));
    }

    [Theory]
    [InlineData("PATCH", "/users/P-1", """{"login":"grace"}""")]
    [InlineData("PUT", "/users/P-2", """{"login":"grace"}""")]
    [InlineData("PUT", "/users/P-1", """{"login":"mallory"}""")]
    public async Task Write_KeyOfAnotherMethodTargetOrBody_Returns422AndKeepsTheUser(
        string method,
        string path,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, """{"login":"grace"}""", null, "\"k-1\"");

        // Act
        var answer = await host.SendAsync(new HttpMethod(method), path, cancellationToken, body, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("idempotency-key-reused", Text(answer.Body, "code"));
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal("grace", Text(read.Body, "login"));
    }

    [Theory]
    [InlineData("POST", HttpStatusCode.Created)]
    [InlineData("PUT", HttpStatusCode.Created)]
    public async Task Create_RetryAfterTheRecordWasDeleted_ReturnsTheRecordedStatusWithoutABodyOrASecondUser(
        string method,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(new HttpMethod(method), "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");
        await host.SendAsync(HttpMethod.Delete, "/users/P-9", cancellationToken);

        // Act
        var retry = await host.SendAsync(
            new HttpMethod(method),
            "/users/P-9",
            cancellationToken,
            Grace,
            null,
            "\"k-1\"");

        // Assert
        Assert.Equal((expected, string.Empty), (retry.Status, retry.Text));
        Assert.Null(retry.EntityTag);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Patch_RetryAfterTheRecordWasDeleted_Returns200WithoutABody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename, null, "\"k-1\"");
        await host.SendAsync(HttpMethod.Delete, "/users/P-1", cancellationToken);

        // Act
        var retry = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, Rename, null, "\"k-1\"");

        // Assert
        Assert.Equal((HttpStatusCode.OK, string.Empty), (retry.Status, retry.Text));
        Assert.Null(retry.EntityTag);
        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_RetryAfterTheRecordReceivedAnotherKey_NamesTheCurrentKey()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");
        var users = await host.ReadScimAsync("/Users", cancellationToken);
        var id = Text(
            users
                .GetProperty("Resources")[0],
            "id");

        await host.Scim.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"replace","path":"externalId","value":"P-10"}]}
            """);

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal("P-10", Text(retry.Body, "personnelNumber"));
    }

    [Fact]
    public async Task Post_RetryOfARefusedRecord_ReturnsTheRecordedStatusAndCodeWithoutTheInput()
    {
        // Arrange
        const string body = """{"login":{"secret":"hunter2"}}""";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var first = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, body, null, "\"k-1\"");

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, body, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, first.Status);
        Assert.Equal(HttpStatusCode.UnprocessableContent, retry.Status);
        Assert.Equal(Text(first.Body, "code"), Text(retry.Body, "code"));
        Assert.Equal(Text(first.Body, "type"), Text(retry.Body, "type"));
        Assert.Equal(
            "The first request with this Idempotency-Key was refused with this problem.",
            Text(retry.Body, "detail"));

        Assert.DoesNotContain("hunter2", first.Text + retry.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_RetryAfterTheMissingMemberWasCreated_RunsAgainAndCreatesTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var refused = await host.SendAsync(HttpMethod.Post, "/groups/G-1", cancellationToken, Team, null, "\"k-1\"");
        await host.CreateScimUserAsync("bob", cancellationToken, ""","externalId":"P-2" """);

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/groups/G-1", cancellationToken, Team, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, refused.Status);
        Assert.Equal(HttpStatusCode.Created, retry.Status);
    }

    [Fact]
    public async Task Post_ClientThatLeavesAfterTheCommit_ReceivesTheCreationOnItsRetry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var policy = new ScimProviderTestPolicy { BeforeResolve = LeaveAfterTheCommit(client, aborted) };
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var left = await Record.ExceptionAsync(() => host.SendAsync(
            HttpMethod.Post,
            "/users/P-9",
            client.Token,
            Grace,
            null,
            "\"k-1\""));

        Assert.IsType<OperationCanceledException>(left, exactMatch: false);
        await aborted.Task.WaitAsync(cancellationToken);

        // WHY: Without this check the test would also pass for a request that ended before its commit.
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));

        // Act
        var retries = 0;
        ScimRestAnswer retry;
        do
        {
            // WHY: The server settles the key after the client has left, which the client cannot observe.
            retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");
        } while (++retries < 200
            && retry.Status == HttpStatusCode.Conflict);

        // Assert
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal("grace", Text(retry.Body, "login"));
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_KeyJustBeforeItsExpiry_IsStillRefusedForAnotherRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new MovableClock();
        await using var host = await StartWithRetentionAsync(clock, cancellationToken);
        await host.SendAsync(HttpMethod.Post, "/users/P-8", cancellationToken, """{"login":"ada"}""", null, "\"k-1\"");
        clock.Advance(TimeSpan.FromMinutes(90) - TimeSpan.FromTicks(1));

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("idempotency-key-reused", Text(answer.Body, "code"));
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_KeyAtItsExpiry_CountsAsUnseenAndCreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new MovableClock();
        await using var host = await StartWithRetentionAsync(clock, cancellationToken);
        await host.SendAsync(HttpMethod.Post, "/users/P-8", cancellationToken, """{"login":"ada"}""", null, "\"k-1\"");
        clock.Advance(TimeSpan.FromMinutes(90));

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(2, await host.CountScimUsersAsync(cancellationToken));
    }

    /// <summary>Cancels the request of the client once its creation is committed, and reports its end.</summary>
    private static Func<ScimProvisioningOperation, CancellationToken, Task> LeaveAfterTheCommit(
        CancellationTokenSource client,
        TaskCompletionSource aborted
    )
    {
        var creations = 0;

        return async (operation, token) =>
        {
            // WHY: The channel authorizes the idempotency key, the creation, its commit and the release of the
            // committed representation, in this order.
            if (operation != ScimProvisioningOperation.Create
                || Interlocked.Increment(ref creations) != 4)
            {
                return;
            }

            await client.CancelAsync();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                aborted.SetResult();
            }
        };
    }

    private static Task<ScimRestTestHost> StartWithRetentionAsync(
        MovableClock clock,
        CancellationToken cancellationToken,
        SettlementGate? gate = null,
        ScimTestLog? log = null
    )
    {
        var channel = ScimRestTestHost.Channel();
        var policy = new ScimProviderTestPolicy
        {
            Log = log,
            ConfigureServices = services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
                if (gate is null)
                {
                    return;
                }

                var store = services.Last(service => service.ServiceType == typeof(IScimIdempotencyStore))
                        .ImplementationType
                    ?? throw new InvalidOperationException("The host registers no idempotency store.");

                services.AddScoped<IScimIdempotencyStore>(provider => new GatedStore(
                    (IScimIdempotencyStore)ActivatorUtilities.CreateInstance(provider, store),
                    gate));
            },
        };

        return ScimRestTestHost.StartAsync(
            cancellationToken,
            policy,
            new ScimRestChannelOptions(channel.Prefix, channel.Users, channel.Groups)
            {
                IdempotencyRetention = TimeSpan.FromMinutes(90),
            });
    }

    /// <summary>A clock that stands still until the test moves it.</summary>
    private sealed class MovableClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _now;

        internal void Advance(
            TimeSpan time
        ) => _now += time;
    }
}
