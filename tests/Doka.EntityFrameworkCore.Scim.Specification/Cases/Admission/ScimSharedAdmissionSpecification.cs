using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedAdmissionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimSharedAdmissionSpecification(
        TServer server
    ) : base(server) { }

    // WHY: Two nodes compete for one admission slot while recovery is tried on the occupied permit; the contract is
    // that the budget stays shared, unverified recovery cannot release it and verified recovery hands it over.
    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_SharedBudgetAcrossNodes_ReleasesTheOccupiedSlotOnlyAfterVerification(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = BuildNode(database);
        await using var second = BuildNode(database);
        await CreateSchemaAsync(first, cancellationToken);
        var a = first.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var b = second.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await a.ConfigureAsync(new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);
        var occupied = await a.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var whileOccupied = await b.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var outstanding = await b.GetOutstandingAsync(cancellationToken);
        var observed = outstanding.Single();
        var unverified = await b.RecoverAsync(observed.Id, (_, _) => Task.FromResult(false), cancellationToken);
        var afterUnverified = await b.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var verified = await b.RecoverAsync(
            observed.Id,
            (row, _) => Task.FromResult(row == observed),
            cancellationToken);

        await using var other = await b.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await occupied.DisposeAsync();
        var afterTheFormerOwnerReleased = await a.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Null(whileOccupied);
        Assert.Single(outstanding);
        Assert.False(unverified);
        Assert.Null(afterUnverified);
        Assert.True(verified);
        Assert.Null(afterTheFormerOwnerReleased);
    }

    // WHY: Queued entries across two instances wait while the limit is reduced; the contract is that the queue is
    // shared, a full queue refuses with 503 and active work keeps its permits until it returns them.
    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_QueueAcrossTwoInstancesWhileLimitIsReduced_RetainsActiveWorkAndServesTheWaiter(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var nodeA = BuildNode(database);
        await using var nodeB = BuildNode(database);
        await CreateSchemaAsync(nodeA, cancellationToken);
        var a = nodeA.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var b = nodeB.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await a.ConfigureAsync(new ScimAdmissionOptions { Capacity = 2 }, cancellationToken);
        var first = await a.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var second = await b.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        await b.ConfigureAsync(
            new ScimAdmissionOptions
            {
                Capacity = 1,
                AllowWaiting = true,
                QueueCapacity = 1,
                MaximumWait = TimeSpan.FromSeconds(5),
            },
            cancellationToken);

        var waiting = b
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        await WaitForQueuedWorkAsync(nodeA, cancellationToken);
        var full = await Record.ExceptionAsync(async () => await a.EnterAsync(
            ScimAdmissionUse.Request,
            cancellationToken));

        await first.DisposeAsync();
        var afterTheFirstRelease = await a.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await second.DisposeAsync();
        await using var claimed = await waiting;
        var outstanding = await a.GetOutstandingAsync(cancellationToken);

        // Assert
        var refused = Assert.IsType<ScimProtocolException>(full);
        Assert.Equal(503, refused.Status);
        Assert.Null(afterTheFirstRelease);
        Assert.Single(outstanding);
    }

    // WHY: A lost acknowledgement is released while a queued entry waits for capacity; the contract is that only the
    // undelivered admission is released and the waiting entry is served once the occupied slot is returned.
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task EnterAsync_FailedAcknowledgement_ReleasesOnlyTheUndeliveredAdmission(
        int databaseLevel,
        int efLevel,
        bool queued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = BuildNode(database);
        await using var second = BuildNode(database);
        await CreateSchemaAsync(first, cancellationToken);
        var observer = second.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await observer.ConfigureAsync(QueueOfOne(), cancellationToken);
        await using var occupied = queued
            ? await observer.EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            : null;

        var before = await observer.GetOutstandingAsync(cancellationToken);
        await using var failingNode = BuildNode(database, new LostAcknowledgement());
        var writer = failingNode.GetRequiredService<EfScimAdmissionCoordinator<Context>>();

        // Act
        var error = await Record.ExceptionAsync(async () => await writer.EnterAsync(
            ScimAdmissionUse.Request,
            cancellationToken));

        var afterTheFailure = await observer.GetOutstandingAsync(cancellationToken);
        var next = observer
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        // WHY: Releasing the occupied slot here is the step that lets the queued entry proceed; the using
        // declaration only covers a failure before this line.
        // ReSharper disable once DisposeOnUsingVariable
        if (occupied is not null)
        {
            await occupied.DisposeAsync();
        }

        await using var recovered = await next;
        var outstanding = await observer.GetOutstandingAsync(cancellationToken);

        // Assert
        var unavailable = Assert.IsType<InvalidOperationException>(error);
        Assert.Equal("Admission acknowledgement unavailable.", unavailable.Message);
        Assert.Equal(before, afterTheFailure);
        Assert.Single(outstanding);
    }

    // WHY: Entering is asynchronous on a database server, so the queue is read until the waiter is recorded;
    // otherwise the next caller could take the only queue place first.
    private static async Task WaitForQueuedWorkAsync(
        ServiceProvider node,
        CancellationToken cancellationToken
    )
    {
        await using var scope = node.CreateAsyncScope();
        var states = scope
            .ServiceProvider
            .GetRequiredService<Context>()
            .Set<ScimAdmissionState>()
            .AsNoTracking();

        while (!(await states
                .Select(state => state.State)
                .SingleAsync(cancellationToken)).Contains("\"Pending\":[{", StringComparison.Ordinal))
        {
            await Task.Delay(10, cancellationToken);
        }
    }

    private static async Task CreateSchemaAsync(
        ServiceProvider node,
        CancellationToken cancellationToken
    )
    {
        await using var scope = node.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<Context>()
            .Database
            .EnsureCreatedAsync(cancellationToken);
    }

    private static ServiceProvider BuildNode(
        ScimTestDatabase database,
        params IInterceptor[] interceptors
    )
    {
        var services = new ServiceCollection();
        services.AddDbContext<Context>(builder =>
        {
            database.UseHost(builder);
            builder
                .UseScimStore("Admission_")
                .AddInterceptors(interceptors);
        });

        services.AddScimSharedAdmission<Context>();

        return services.BuildServiceProvider();
    }

    private sealed class LostAcknowledgement : DbCommandInterceptor
    {
        private int _fail = 1;

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (result == 1
                && command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal)
                && Interlocked.Exchange(ref _fail, 0) == 1)
            {
                throw new InvalidOperationException("Admission acknowledgement unavailable.");
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class Context : DbContext
    {
        public Context(
            DbContextOptions<Context> options
        ) : base(options) { }
    }
}
