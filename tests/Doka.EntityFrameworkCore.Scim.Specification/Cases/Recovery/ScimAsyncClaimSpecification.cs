using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimAsyncClaimSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAsyncClaimSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope ClaimScope => new("tenant", "source", "actor");

    [Theory]
    [DatabaseLines]
    public async Task GetBacklogAsync_TwoAcceptedOperationsBeforeAnyClaim_CountsBothAsWaiting(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);

        // Act
        var before = await claims.Store.GetBacklogAsync(DateTimeOffset.MinValue, cancellationToken);

        // Assert
        Assert.Equal(new ScimAsyncBacklog(2, 0, 0), before);
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_PendingOperation_StartsItAtTheClaimInstant(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);
        if ((await claims.Store.FindAsync(intent.TransactionId, ClaimScope, cancellationToken))?.Started is not null)
        {
            throw new InvalidOperationException("The accepted intent was started before the claim.");
        }

        // Act
        var claimed = await claims.Store.ClaimAsync(intent, cancellationToken);

        // Assert
        Assert.NotNull(claimed);
        var record = await claims.Store.FindAsync(intent.TransactionId, ClaimScope, cancellationToken);
        Assert.Equal(claimed, record?.Started);
        Assert.Null(record?.Completed);
        Assert.True(record?.Accepted <= claimed);
    }

    // WHY: A claim never takes the work out of recovery: both operations stay in the pending window.
    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_PendingOperation_KeepsItInThePendingWindow(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);

        // Act
        await claims.Store.ClaimAsync(intent, cancellationToken);

        // Assert
        Assert.Equal(2, (await claims.Store.FindPendingAsync(8, null, cancellationToken)).Count);
    }

    [Theory]
    [DatabaseLines(-1L, 1, 1, 0)]
    [DatabaseLines(0L, 1, 1, 0)]
    [DatabaseLines(1L, 1, 0, 1)]
    public async Task GetBacklogAsync_OneOfTwoOperationsClaimed_CountsTheClaimActiveUpToItsInstantAndStaleAfter(
        int databaseLevel,
        int efLevel,
        long ticksAfterTheClaim,
        int waiting,
        int active,
        int stale
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        await AcceptAsync(claims.Store, cancellationToken);
        var claimed = await claims.Store.ClaimAsync(intent, cancellationToken)
            ?? throw new InvalidOperationException("The accepted intent could not be claimed.");

        var boundary = ticksAfterTheClaim < 0
            ? DateTimeOffset.MinValue
            : claimed + TimeSpan.FromTicks(ticksAfterTheClaim);

        // Act
        var backlog = await claims.Store.GetBacklogAsync(boundary, cancellationToken);

        // Assert
        Assert.Equal(new ScimAsyncBacklog(waiting, active, stale), backlog);
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_ClaimedOperationAgain_IssuesALaterClaim(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var older = await claims.Store.ClaimAsync(intent, cancellationToken);

        // Act
        var newer = await ClaimAgainUntilLaterAsync(claims.Store, intent, older, cancellationToken);

        // Assert
        Assert.True(older < newer);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReleaseClaimAsync_OlderOfTwoClaims_LeavesTheNewerClaimActive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var older = await claims.Store.ClaimAsync(intent, cancellationToken)
            ?? throw new InvalidOperationException("The accepted intent could not be claimed.");

        var newer = await ClaimAgainUntilLaterAsync(claims.Store, intent, older, cancellationToken);

        // Act
        await claims.Store.ReleaseClaimAsync(intent, older, cancellationToken);

        // Assert
        Assert.Equal(
            newer,
            (await claims.Store.FindAsync(intent.TransactionId, ClaimScope, cancellationToken))?.Started);

        Assert.Equal(
            new ScimAsyncBacklog(0, 1, 0),
            await claims.Store.GetBacklogAsync(DateTimeOffset.MinValue, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReleaseClaimAsync_CurrentClaimAfterTheOlderRelease_ReadsAsWaitingAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var older = await claims.Store.ClaimAsync(intent, cancellationToken)
            ?? throw new InvalidOperationException("The accepted intent could not be claimed.");

        var newer = await ClaimAgainUntilLaterAsync(claims.Store, intent, older, cancellationToken)
            ?? throw new InvalidOperationException("The intent could not be claimed again.");

        await claims.Store.ReleaseClaimAsync(intent, older, cancellationToken);

        // Act
        await claims.Store.ReleaseClaimAsync(intent, newer, cancellationToken);

        // Assert
        var released = await claims.Store.FindAsync(intent.TransactionId, ClaimScope, cancellationToken);
        Assert.NotNull(released);
        Assert.Null(released.Started);
        Assert.Equal(
            new ScimAsyncBacklog(1, 0, 0),
            await claims.Store.GetBacklogAsync(DateTimeOffset.MinValue, cancellationToken));

        Assert.Equal(
            new ScimAsyncBacklog(1, 0, 0),
            await claims.Store.GetBacklogAsync(DateTimeOffset.MaxValue, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ClaimAsync_OperationThatIsNotPending_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);

        // Act
        var claimed = await claims.Store.ClaimAsync(UnknownTwin(intent), cancellationToken);

        // Assert
        Assert.Null(claimed);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReleaseClaimAsync_OperationThatIsNotPending_ChangesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claims = await OpenClaimStoreAsync(databaseLevel, efLevel, cancellationToken);
        var intent = await AcceptAsync(claims.Store, cancellationToken);
        var unknown = UnknownTwin(intent);
        await claims.Store.ClaimAsync(unknown, cancellationToken);

        // Act
        await claims.Store.ReleaseClaimAsync(unknown, DateTimeOffset.UnixEpoch, cancellationToken);

        // Assert
        var record = await claims.Store.FindAsync(intent.TransactionId, ClaimScope, cancellationToken);
        Assert.NotNull(record);
        Assert.Null(record.Started);
        Assert.Equal(
            new ScimAsyncBacklog(1, 0, 0),
            await claims.Store.GetBacklogAsync(DateTimeOffset.MinValue, cancellationToken));
    }

    private static ScimAsyncIntent UnknownTwin(
        ScimAsyncIntent intent
    ) => intent with
    {
        TransactionId = Guid
            .NewGuid()
            .ToString("N"),
    };

    /// <summary>Claims the operation again until the store issues a claim instant after the older one.</summary>
    private static async Task<DateTimeOffset?> ClaimAgainUntilLaterAsync(
        IScimAsyncStore store,
        ScimAsyncIntent intent,
        DateTimeOffset? older,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset? newer;
        do
        {
            newer = await store.ClaimAsync(intent, cancellationToken);
        } while (newer == older);

        return newer;
    }

    private async Task<ClaimStore> OpenClaimStoreAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        return new ClaimStore(database, await BuildAsync(database, cancellationToken));
    }

    private static async Task<ScimAsyncIntent> AcceptAsync(
        IScimAsyncStore store,
        CancellationToken cancellationToken
    )
    {
        var intent = new ScimAsyncIntent(
            Guid
                .NewGuid()
                .ToString("N"),
            ClaimScope,
            "User",
            "PATCH",
            "subject",
            RandomNumberGenerator.GetBytes(64))
        {
            CollectionKey = ScimAsyncIntent.CollectionKeyFor(ScimIdentityResourceTypes.User),
        };

        await store.AcceptAsync(intent, cancellationToken);

        return intent;
    }

    private static async Task<ServiceProvider> BuildAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken
    )
    {
        var services = new ServiceCollection();
        services.AddDbContext<Host>(options => database.UseHost(options));
        services.AddScimResourceStore<Host>("Claim_");
        var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        return provider;
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    /// <summary>Database, provider and scope of one claim case, disposed in reverse order.</summary>
    private sealed class ClaimStore : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;

        internal ClaimStore(
            ScimTestDatabase database,
            ServiceProvider provider
        )
        {
            _database = database;
            _provider = provider;
            _scope = provider.CreateAsyncScope();
        }

        internal IScimAsyncStore Store => _scope.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
            await _database.DisposeAsync();
        }
    }
}
