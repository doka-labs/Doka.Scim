using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string Grace = """{"login":"grace","name":{"first":"Grace"}}""";

    private const string IdempotencyType =
        "https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#idempotency-key-";

    [Fact]
    public async Task Post_NewKeyWithAnIdempotencyKey_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
        Assert.Equal(ScimProviderTestHost.BasePath + "/hr/users/P-9", answer.Location);
        Assert.Equal(
            "grace",
            answer
                .Body
                .GetProperty("login")
                .GetString());

        Assert.Equal(
            "P-9",
            answer
                .Body
                .GetProperty("personnelNumber")
                .GetString());
    }

    [Fact]
    public async Task Post_RetryWithTheSameKeyAndBody_ReplaysTheAnswerWithoutASecondUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var first = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Created, first.Status);
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal(first.Text, retry.Text);
        Assert.Equal(first.Location, retry.Location);
        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_SameKeyWithADifferentBody_Returns422ProblemAndKeepsTheFirstUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-9",
            cancellationToken,
            """{"login":"mallory"}""",
            null,
            "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.UnprocessableContent, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.Equal(
            IdempotencyType + "reused",
            answer
                .Body
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "Idempotency-Key is already used",
            answer
                .Body
                .GetProperty("title")
                .GetString());

        var read = await host.SendAsync(HttpMethod.Get, "/users/P-9", cancellationToken);
        Assert.Equal(
            "grace",
            read
                .Body
                .GetProperty("login")
                .GetString());
    }

    [Fact]
    public async Task Post_WithoutAnIdempotencyKey_Returns400ProblemAndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal(
            IdempotencyType + "missing",
            answer
                .Body
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "Idempotency-Key is missing",
            answer
                .Body
                .GetProperty("title")
                .GetString());

        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_IdempotencyKeyThatIsNoStructuredString_Returns400ProblemAndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "k-1");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal(
            IdempotencyType + "malformed",
            answer
                .Body
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "Idempotency-Key is malformed",
            answer
                .Body
                .GetProperty("title")
                .GetString());

        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_EmptyIdempotencyKey_Returns400UnacceptableProblemAndCreatesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"\"");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal(
            IdempotencyType + "unacceptable",
            answer
                .Body
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "Idempotency-Key is unacceptable",
            answer
                .Body
                .GetProperty("title")
                .GetString());

        Assert.Equal(
            "The Idempotency-Key is empty; a key must identify the request it belongs to.",
            answer
                .Body
                .GetProperty("detail")
                .GetString());

        Assert.Equal(0, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_IdempotencyKeyWithParameters_IgnoresTheParametersAndCreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-9",
            cancellationToken,
            Grace,
            null,
            "\"k-1\";a=1;b=?0");

        // Assert
        Assert.Equal(HttpStatusCode.Created, answer.Status);
    }

    [Fact]
    public async Task Post_RetryAfterA412WhoseConditionNowHolds_RunsAgainAndCreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("other", cancellationToken, ""","externalId":"P-9" """);
        var failed = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-9",
            cancellationToken,
            Grace,
            null,
            "\"k-1\"",
            ifNoneMatch: "*");

        await host.SendAsync(HttpMethod.Delete, "/users/P-9", cancellationToken);

        // Act
        var retry = await host.SendAsync(
            HttpMethod.Post,
            "/users/P-9",
            cancellationToken,
            Grace,
            null,
            "\"k-1\"",
            ifNoneMatch: "*");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, failed.Status);
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal(
            "grace",
            retry
                .Body
                .GetProperty("login")
                .GetString());
    }

    [Fact]
    public async Task Post_KeyOfAnExistingUser_Returns409AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);

        // Act
        var answer = await host.SendAsync(HttpMethod.Post, "/users/P-1", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, answer.Status);
        Assert.Equal(
            "uniqueness",
            answer
                .Body
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(1, await host.CountScimUsersAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_RetryWhileTheFirstRequestRuns_Returns409Outstanding()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var searches = 0;
        var policy = new ScimProviderTestPolicy
        {
            BeforeResolve = async (operation, token) =>
            {
                if (operation == ScimProvisioningOperation.Search
                    && Interlocked.Increment(ref searches) == 1)
                {
                    entered.SetResult();
                    await release.Task.WaitAsync(token);
                }
            },
        };

        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var first = host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");
        await entered.Task.WaitAsync(cancellationToken);

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-9", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        release.SetResult();
        Assert.Equal(HttpStatusCode.Conflict, retry.Status);
        Assert.Equal(
            "A request is outstanding for this Idempotency-Key",
            retry
                .Body
                .GetProperty("title")
                .GetString());

        Assert.Equal(HttpStatusCode.Created, (await first).Status);
    }

    [Fact]
    public async Task Post_RetryAfterAConflictAnswer_RunsTheRequestAgain()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var conflict = await host.SendAsync(HttpMethod.Post, "/users/P-1", cancellationToken, Grace, null, "\"k-1\"");
        await host.Scim.AnswerAsync(HttpMethod.Delete, "/Users/" + id, cancellationToken);

        // Act
        var retry = await host.SendAsync(HttpMethod.Post, "/users/P-1", cancellationToken, Grace, null, "\"k-1\"");

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, conflict.Status);
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.Equal(
            "grace",
            retry
                .Body
                .GetProperty("login")
                .GetString());
    }
}
