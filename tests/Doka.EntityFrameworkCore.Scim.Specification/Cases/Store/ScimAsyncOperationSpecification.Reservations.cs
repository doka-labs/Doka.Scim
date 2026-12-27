using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     The identifier that an accepted creation reserves: no other creation gets it, a failed creation names nothing
///     else, and a lost confirmation does not create a second resource.
/// </summary>
public abstract partial class ScimAsyncOperationSpecification<TServer>
{
    private const string ReservedId = "reserved-subject";

    private const string Dora = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"dora"}
        """;

    // WHY: The resource of a failed creation does not exist. The completion names the reserved subject and carries
    // the error, but no location and no version that a client could follow.
    [Theory]
    [DatabaseLines]
    public async Task RunPassAsync_NameTakenAfterTheAcceptance_CompletesWith409WithoutALocation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true);
        var transaction = await AcceptOneAsync(channel, Bob, cancellationToken);
        await AcceptAsync(channel, [], cancellationToken);

        // Act
        await channel
            .Executor()
            .RunPassAsync(cancellationToken);

        // Assert
        var completion = await ReadCompletionAsync(channel, transaction, cancellationToken);
        Assert.Equal("409", Status(completion));
        Assert.False(completion.TryGetProperty("location", out _));
        Assert.False(completion.TryGetProperty("version", out _));
        Assert.Equal(1, await CountUsersAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_DeferredCreationWithTheIdOfAnExistingUser_Returns409WithoutAnOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartWithOneIdAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true);
        await AcceptAsync(channel, [], cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => AcceptAsync(
            channel,
            ScimResourceOperationValues.RespondAsync,
            cancellationToken,
            Dora));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Null(await FindPendingEndAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_CreationWithAnIdThatAPendingOperationReserved_LeavesTheIdToTheOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartWithOneIdAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true);
        var transaction = await AcceptOneAsync(channel, Bob, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => AcceptAsync(channel, [], cancellationToken, Dora));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Conflict,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        await channel
            .Executor()
            .RunPassAsync(cancellationToken);

        var completion = await ReadCompletionAsync(channel, transaction, cancellationToken);
        Assert.Equal("201", Status(completion));
        Assert.Equal(["bob"], await UserNamesAsync(host, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_DeferredAndDirectCreationRaceForOneId_AdmitsExactlyOne(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartWithOneIdAsync(database, cancellationToken);
        using var channel = new Channel(host.Provider, true);

        // Act
        var failures = await Task.WhenAll(
            AcceptanceErrorAsync(channel, ScimResourceOperationValues.RespondAsync, Bob, cancellationToken),
            AcceptanceErrorAsync(channel, [], Dora, cancellationToken));

        // Assert
        var refused = Assert.IsType<ScimProtocolException>(Assert.Single(failures, failure => failure is not null));

        Assert.Equal(ScimHttpStatusCodes.Conflict, refused.Status);
        var pending = await FindPendingEndAsync(host, cancellationToken) is null
            ? 0
            : 1;

        Assert.Equal(1, pending + await CountUsersAsync(host, cancellationToken));
    }

    // WHY: The worker cannot know whether a commit without an answer reached the database. The next attempt finds
    // either a pending operation or its completion, and the reserved identifier keeps the retry to the same resource.
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task RunPassAsync_CommitOfTheCreationWithoutConfirmation_CreatesOneUserWithTheReservedId(
        int databaseLevel,
        int efLevel,
        bool committed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = new ScimTransientCommitFailure(ScimTransientCommitFailure.ProvisioningWrite)
        {
            Armed = false,
            AfterCommit = committed,
        };

        var clock = new ScimAsyncRetryLab.RetryClock { Now = DateTimeOffset.UtcNow };
        await using var host = await ScimAdapterHost.StartAsync(
            database,
            _ => { },
            builder => builder.AddInterceptors(failure),
            cancellationToken,
            services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.AddSingleton(new ScimResourceIdAllocator((_, _, _) => ReservedId));
            });

        using var channel = new Channel(host.Provider, true);
        var transaction = await AcceptOneAsync(channel, Bob, cancellationToken);
        failure.Armed = true;
        await channel
            .Executor(clock)
            .RunPassAsync(cancellationToken);

        failure.Armed = false;
        clock.Now += new ScimAsyncOptions().RetryDelay;

        // Act
        await channel
            .Executor(clock)
            .RunPassAsync(cancellationToken);

        // Assert
        Assert.True(failure.Commits > 0);
        var completion = await ReadCompletionAsync(channel, transaction, cancellationToken);
        Assert.Equal("201", Status(completion));
        await using var read = host.CreateScope();
        var db = read.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        Assert.Equal(1, await CountUsersAsync(host, cancellationToken));
        var entry = await db
            .Set<ScimJournalEntry>()
            .SingleAsync(cancellationToken);

        Assert.Equal(ReservedId, entry.ResourceId);
    }

    /// <summary>Starts a host that offers the same identifier to every creation.</summary>
    private static Task<ScimAdapterHost> StartWithOneIdAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    ) => ScimAdapterHost.StartAsync(
        database,
        _ => { },
        _ => { },
        cancellationToken,
        services => services.AddSingleton(new ScimResourceIdAllocator((_, _, _) => ReservedId)));

    private static async Task<string> AcceptOneAsync(
        Channel channel,
        string body,
        CancellationToken cancellationToken
    )
    {
        var outcome = await AcceptAsync(channel, ScimResourceOperationValues.RespondAsync, cancellationToken, body);

        return outcome.Accepted?.Transaction
            ?? throw new InvalidOperationException("The arranged write was not accepted.");
    }

    private static Task<Exception?> AcceptanceErrorAsync(
        Channel channel,
        string[] prefer,
        string body,
        CancellationToken cancellationToken
    ) => Record
        .ExceptionAsync(() => AcceptAsync(channel, prefer, cancellationToken, body))
        .AsTask();

    private static async Task<JsonElement> ReadCompletionAsync(
        Channel channel,
        string transaction,
        CancellationToken cancellationToken
    )
    {
        var result = await ReadResultAsync(channel, transaction, ScimHttpMethods.Get, cancellationToken);
        var body = result.Representation?.Body
            ?? throw new InvalidOperationException("The operation has no completion.");

        var claims = ScimSetCodec.Verify(Encoding.ASCII.GetString(body), "issuer", "audience", channel.Key);

        return claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);
    }

    private static string? Status(
        JsonElement completion
    ) => completion
        .GetProperty("status")
        .GetString();

    private static async Task<string[]> UserNamesAsync(
        ScimAdapterHost host,
        CancellationToken cancellationToken
    )
    {
        await using var read = host.CreateScope();

        return await read
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimUser>()
            .Select(user => user.UserName)
            .ToArrayAsync(cancellationToken);
    }
}
