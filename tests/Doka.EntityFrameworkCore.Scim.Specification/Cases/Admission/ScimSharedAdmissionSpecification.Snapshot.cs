using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedAdmissionSpecification<TServer>
{
    // WHY: Snapshots taken while empty, while three permits are held and after one is released form one ordered
    // sequence; the contract is that every instance counts the permit history by use at each point.
    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_PermitsHeldAndReleasedAcrossInstances_CountsThemByTheirUse(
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
        await a.ConfigureAsync(new ScimAdmissionOptions { Capacity = 4 }, cancellationToken);

        // Act
        var empty = await b.GetSnapshotAsync(cancellationToken);
        var request = await a.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await using var worker = await a.EnterAsync(ScimAdmissionUse.Worker, cancellationToken);
        await using var reservation = await b.EnterAsync(ScimAdmissionUse.SerialReservation, cancellationToken);
        var seenByA = await a.GetSnapshotAsync(cancellationToken);
        var seenByB = await b.GetSnapshotAsync(cancellationToken);
        await request.DisposeAsync();
        var afterTheRelease = await b.GetSnapshotAsync(cancellationToken);

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(4, 0, 0, 0, 0), CountsOf(empty));
        Assert.Equal(new ScimAdmissionSnapshot(4, 1, 1, 1, 0), CountsOf(seenByA));
        Assert.Equal(seenByA, seenByB);
        Assert.Equal(3, seenByB.Active);
        Assert.Equal(new ScimAdmissionSnapshot(4, 0, 1, 1, 0), CountsOf(afterTheRelease));
    }

    // WHY: Queueing, serving and releasing one entry form one ordered sequence; the contract is that the entry counts
    // as waiting while queued, under its own use while served and no longer after its release.
    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_QueuedEntryServedAndReleased_CountsItAsWaitingUntilServedUnderItsUse(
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
        await a.ConfigureAsync(QueueOfOne(), cancellationToken);
        var holder = await a.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var entering = b
            .EnterAsync(ScimAdmissionUse.Worker, cancellationToken)
            .AsTask();

        await WaitForQueuedWorkAsync(first, cancellationToken);
        var queued = await a.GetSnapshotAsync(cancellationToken);
        await holder.DisposeAsync();
        var served = await entering;
        var whileServed = await a.GetSnapshotAsync(cancellationToken);
        await served.DisposeAsync();
        var afterTheRelease = await a.GetSnapshotAsync(cancellationToken);

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(1, 1, 0, 0, 1), CountsOf(queued));
        Assert.Equal(new ScimAdmissionSnapshot(1, 0, 1, 0, 0), CountsOf(whileServed));
        Assert.Equal(new ScimAdmissionSnapshot(1, 0, 0, 0, 0), CountsOf(afterTheRelease));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetSnapshotAsync_ReaderClockPastTheQueuedWait_StillCountsTheQueuedEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = BuildNode(database);
        await using var second = BuildNode(database);
        await using var later = BuildNode(database, new LaterClock(TimeSpan.FromMinutes(2)));
        await CreateSchemaAsync(first, cancellationToken);
        var a = first.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var b = second.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var reader = later.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await a.ConfigureAsync(QueueOfOne(), cancellationToken);
        var holder = await a.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var entering = b
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        await WaitForQueuedWorkAsync(first, cancellationToken);
        var inTime = await a.GetSnapshotAsync(cancellationToken);

        // Act
        var seenAhead = await reader.GetSnapshotAsync(cancellationToken);
        var unchanged = await a.GetSnapshotAsync(cancellationToken);

        // WHY: Releasing the holder serves the queued entry, so its wait does not outlive the test.
        await holder.DisposeAsync();
        await using var served = await entering;

        // Assert
        Assert.Equal(new ScimAdmissionSnapshot(1, 1, 0, 0, 1), CountsOf(inTime));

        // WHY: The clocks of two hosts are not comparable, so a clock that runs ahead ends nobody's wait.
        Assert.Equal(new ScimAdmissionSnapshot(1, 1, 0, 0, 1), CountsOf(seenAhead));
        Assert.Equal(CountsOf(inTime), CountsOf(unchanged));
    }

    /// <summary>Returns only the counts, for cases whose budget also describes its scope and queue.</summary>
    private static ScimAdmissionSnapshot CountsOf(
        ScimAdmissionSnapshot snapshot
    ) => new(snapshot.Capacity, snapshot.Requests, snapshot.Workers, snapshot.SerialReservations, snapshot.Waiting);

    private static ScimAdmissionOptions QueueOfOne() => new()
    {
        Capacity = 1,
        AllowWaiting = true,
        QueueCapacity = 1,

        // WHY: The queued entry must outlast a slow database; the default wait of one second does not.
        MaximumWait = TimeSpan.FromMinutes(1),
    };

    private static ServiceProvider BuildNode(
        ScimTestDatabase database,
        TimeProvider clock
    )
    {
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddDbContext<Context>(builder =>
        {
            database.UseHost(builder);
            builder.UseScimStore("Admission_");
        });

        services.AddScimSharedAdmission<Context>();

        return services.BuildServiceProvider();
    }

    /// <summary>A host whose clock runs ahead of the others by a fixed span.</summary>
    private sealed class LaterClock : TimeProvider
    {
        private readonly TimeSpan _ahead;

        public LaterClock(
            TimeSpan ahead
        )
        {
            _ahead = ahead;
        }

        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + _ahead;
    }
}
