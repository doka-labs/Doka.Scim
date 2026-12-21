using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedAdmissionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task EnterAsync_CoordinationStoreUnreachable_FailsWithoutGrantingASubstitutePermit(
        int databaseLevel,
        int efLevel,
        bool updatesOnly
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var observer = BuildNode(database);
        await using var failing = BuildNode(database, outage);
        await CreateSchemaAsync(observer, cancellationToken);
        var observed = observer.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var coordinator = failing.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await observed.ConfigureAsync(new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);

        // Act
        outage.Begin(updatesOnly);
        var entering = await Record.ExceptionAsync(async ()
            => await coordinator.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        var trying = await Record.ExceptionAsync(async ()
            => await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken));

        var duringOutage = await observed.GetOutstandingAsync(cancellationToken);
        await using var onlyPermit = await observed.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        outage.End();
        var afterRecovery = await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Equal(
            ScimAdmissionOutage.Detail,
            Assert.IsType<DbException>(entering, exactMatch: false)
                .Message);

        Assert.Equal(
            ScimAdmissionOutage.Detail,
            Assert.IsType<DbException>(trying, exactMatch: false)
                .Message);

        Assert.Empty(duringOutage);
        Assert.Null(afterRecovery);
    }

    [Theory]
    [DatabaseLines]
    public async Task DisposeAsync_CoordinationStoreUnreachable_KeepsThePermitOccupiedUntilTheReleaseIsRepeated(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var observer = BuildNode(database);
        await using var failing = BuildNode(database, outage);
        await CreateSchemaAsync(observer, cancellationToken);
        var observed = observer.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        var coordinator = failing.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await observed.ConfigureAsync(new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);
        var permit = await coordinator.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        outage.Begin();
        var releasing = await Record.ExceptionAsync(async () => await permit.DisposeAsync());
        var duringOutage = await observed.GetOutstandingAsync(cancellationToken);
        var refusedDuringOutage = await observed.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        outage.End();
        var refusedAfterRecovery = await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await permit.DisposeAsync();
        var afterRepeatedRelease = await observed.GetOutstandingAsync(cancellationToken);
        await using var reused = await observed.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Equal(
            ScimAdmissionOutage.Detail,
            Assert.IsType<DbException>(releasing, exactMatch: false)
                .Message);

        Assert.Single(duringOutage);
        Assert.Null(refusedDuringOutage);
        Assert.Null(refusedAfterRecovery);
        Assert.Empty(afterRepeatedRelease);
        Assert.NotNull(reused);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfigureAsync_CoordinationStoreUnreachable_FailsAndKeepsThePolicy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var outage = new ScimAdmissionOutage();
        await using var node = BuildNode(database, outage);
        await CreateSchemaAsync(node, cancellationToken);
        var coordinator = node.GetRequiredService<EfScimAdmissionCoordinator<Context>>();
        await coordinator.ConfigureAsync(new ScimAdmissionOptions { Capacity = 1 }, cancellationToken);

        // Act
        outage.Begin();
        var configuring = await Record.ExceptionAsync(() => coordinator.ConfigureAsync(
            new ScimAdmissionOptions { Capacity = 2 },
            cancellationToken));

        outage.End();
        await using var first = await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var second = await coordinator.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Assert
        Assert.Equal(
            ScimAdmissionOutage.Detail,
            Assert.IsType<DbException>(configuring, exactMatch: false)
                .Message);

        Assert.NotNull(first);
        Assert.Null(second);
    }

    [Theory]
    [DatabaseLines]
    public async Task ConfigureAsync_CapacityReducedBelowTheActivePermits_KeepsThemAndRefusesEntriesUntilOneIsFree(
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
        await a.ConfigureAsync(new ScimAdmissionOptions { Capacity = 3 }, cancellationToken);
        var active = new[]
        {
            await a.EnterAsync(ScimAdmissionUse.Request, cancellationToken),
            await b.EnterAsync(ScimAdmissionUse.Request, cancellationToken),
            await a.EnterAsync(ScimAdmissionUse.Request, cancellationToken),
        };

        var before = await a.GetOutstandingAsync(cancellationToken);

        // Act
        await b.ConfigureAsync(new ScimAdmissionOptions { Capacity = 2 }, cancellationToken);
        var kept = await b.GetOutstandingAsync(cancellationToken);
        var refusedAboveCapacity = await a.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await active[0]
            .DisposeAsync();

        var refusedAtCapacity = await b.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await active[1]
            .DisposeAsync();

        await using var admittedBelowCapacity = await a.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await active[2]
            .DisposeAsync();

        // Assert
        Assert.Equal(3, before.Length);
        Assert.Equal(
            before
                .OrderBy(permit => permit.Id)
                .ToArray(),
            kept
                .OrderBy(permit => permit.Id)
                .ToArray());

        Assert.Null(refusedAboveCapacity);
        Assert.Null(refusedAtCapacity);
        Assert.NotNull(admittedBelowCapacity);
    }
}
