using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";

    protected ScimAdmissionQueueSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(2, null, 2)]
    [DatabaseLines(2, 1, 1)]
    [DatabaseLines(1, 2, 2)]
    public async Task EnterAsync_CapacityOccupied_QueuesCallersUpToTheEffectiveQueueCapacity(
        int databaseLevel,
        int efLevel,
        int capacity,
        int? queueCapacity,
        int expectedWaiting
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(capacity, queueCapacity), cancellationToken);
        var held = await HoldAsync(admission, capacity, cancellationToken);

        // Act
        var waiting = await QueueAsync(admission, clock, expectedWaiting, cancellationToken);
        var stillWaiting = waiting.Count(waiter => !waiter.Entering.IsCompleted);
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);
        await ServeAsync(held, waiting, clock);

        // Assert
        Assert.Equal(expectedWaiting, stillWaiting);
        Assert.Equal(capacity, outstanding.Length);
    }

    [Theory]
    [DatabaseLines(2, null, 2)]
    [DatabaseLines(2, 1, 1)]
    [DatabaseLines(1, 2, 2)]
    public async Task EnterAsync_EffectiveQueueCapacityWaiting_Rejects503AndKeepsTheWaiters(
        int databaseLevel,
        int efLevel,
        int capacity,
        int? queueCapacity,
        int expectedWaiting
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(capacity, queueCapacity), cancellationToken);
        var held = await HoldAsync(admission, capacity, cancellationToken);
        var waiting = await QueueAsync(admission, clock, expectedWaiting, cancellationToken);

        // Act
        var parkedInstead = clock.NextPark;
        var entering = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        var failureFailure = await Record.ExceptionAsync(() => SettledAsync(entering, parkedInstead));

        var stillWaiting = waiting.Count(waiter => !waiter.Entering.IsCompleted);
        await ServeAsync(held, waiting, clock);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Equal(expectedWaiting, stillWaiting);
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(-1)]
    public async Task ConfigureAsync_QueueCapacityNotPositive_ThrowsAndKeepsThePolicy(
        int databaseLevel,
        int efLevel,
        int queueCapacity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var node = BuildNode(database, new ParkingClock());
        var admission = await StartAsync(node, new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);
        var invalid = new ScimAdmissionOptions
        {
            Capacity = 2,
            AllowWaiting = true,
            QueueCapacity = queueCapacity,
        };

        // Act
        var failureFailure = await Record.ExceptionAsync(() => admission.ConfigureAsync(invalid, cancellationToken));

        await using var first = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await using var second = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(failureFailure);
        Assert.Equal("options", failure.ParamName);
        Assert.NotNull(first);
        Assert.Null(second);
    }

    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_PermitReturnedOneTickBeforeTheDeadline_AdmitsTheWaiter(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        clock.Now = queueEntry + TimeSpan.FromSeconds(1) - TimeSpan.FromTicks(1);

        // Act
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiting[0]
            .Parked
            .Resume();

        await using var granted = await SettledAsync(waiting[0].Entering, parkedAgain);
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        Assert.NotNull(granted);
        Assert.Single(outstanding);
    }

    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_PermitReturnedExactlyAtTheDeadline_Rejects503AndKeepsThePermitFree(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ParkingClock();
        await using var node = BuildNode(database, clock);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        var queueEntry = clock.Now;
        var waiting = await QueueAsync(admission, clock, 1, cancellationToken);
        clock.Now = queueEntry + TimeSpan.FromSeconds(1);

        // Act
        await held[0]
            .DisposeAsync();

        var parkedAgain = clock.NextPark;
        waiting[0]
            .Parked
            .Resume();

        var failureFailure = await Record.ExceptionAsync(() => SettledAsync(waiting[0].Entering, parkedAgain));

        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
        Assert.Null(failure.ScimType);
        Assert.Equal(Occupied, failure.Message);
        Assert.Empty(outstanding);
    }

    private static ScimAdmissionOptions Waiting(
        int capacity,
        int? queueCapacity
    ) => queueCapacity is { } queue
        ? new ScimAdmissionOptions
        {
            Capacity = capacity,
            AllowWaiting = true,
            QueueCapacity = queue,
        }
        : new ScimAdmissionOptions
        {
            Capacity = capacity,
            AllowWaiting = true,
        };

    private static async Task<EfScimAdmissionCoordinator<Context>> StartAsync(
        ServiceProvider node,
        ScimAdmissionOptions options,
        CancellationToken cancellationToken
    )
    {
        await using (var scope = node.CreateAsyncScope())
        {
            await scope
                .ServiceProvider
                .GetRequiredService<Context>()
                .Database
                .EnsureCreatedAsync(cancellationToken);
        }

        var admission = node.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await admission.ConfigureAsync(options, cancellationToken);

        return admission;
    }

    private static async Task<List<IScimAdmissionLease>> HoldAsync(
        EfScimAdmissionCoordinator<Context> admission,
        int count,
        CancellationToken cancellationToken
    )
    {
        List<IScimAdmissionLease> leases = [];
        for (var index = 0; index < count; index++)
        {
            leases.Add(await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));
        }

        return leases;
    }

    /// <summary>Enters one caller after the other; returns each once it is parked for its next look.</summary>
    private static async Task<List<(Task<IScimAdmissionLease> Entering, ParkedTimer Parked)>> QueueAsync(
        EfScimAdmissionCoordinator<Context> admission,
        ParkingClock clock,
        int count,
        CancellationToken cancellationToken
    )
    {
        var waiting = new List<(Task<IScimAdmissionLease> Entering, ParkedTimer Parked)>();
        for (var index = 0; index < count; index++)
        {
            var parking = clock
                .ParkedAsync(cancellationToken)
                .AsTask();

            var entering = admission
                .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
                .AsTask();

            // WHY: An entry that ends instead of waiting would never park, so it ends the case here.
            if (await Task.WhenAny(parking, entering) != parking)
            {
                await (await entering).DisposeAsync();
                throw new InvalidOperationException("The entry was admitted instead of being queued.");
            }

            waiting.Add((entering, await parking));
        }

        return waiting;
    }

    /// <summary>Returns the held permits and lets the waiters look again in their queue order.</summary>
    private static async Task ServeAsync(
        List<IScimAdmissionLease> held,
        List<(Task<IScimAdmissionLease> Entering, ParkedTimer Parked)> waiting,
        ParkingClock clock
    )
    {
        foreach (var lease in held)
        {
            await lease.DisposeAsync();
        }

        foreach (var (entering, parked) in waiting)
        {
            var parkedAgain = clock.NextPark;
            parked.Resume();
            await (await SettledAsync(entering, parkedAgain)).DisposeAsync();
        }
    }

    /// <summary>Returns the entry once it ended; fails if it parked for another look instead.</summary>
    private static async Task<IScimAdmissionLease> SettledAsync(
        Task<IScimAdmissionLease> entering,
        Task parkedInstead
    )
    {
        if (await Task.WhenAny(entering, parkedInstead) != entering)
        {
            throw new InvalidOperationException("The entry parked again instead of settling.");
        }

        return await entering;
    }

    private static ServiceProvider BuildNode(
        ScimTestDatabase database,
        ParkingClock clock,
        params IInterceptor[] interceptors
    )
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(clock);
        services.AddDbContext<Context>(builder =>
        {
            database.UseHost(builder);
            builder
                .UseScimStore("Queue_")
                .AddInterceptors(interceptors);
        });

        services.AddScimSharedAdmission<Context>();

        return services.BuildServiceProvider();
    }
}
