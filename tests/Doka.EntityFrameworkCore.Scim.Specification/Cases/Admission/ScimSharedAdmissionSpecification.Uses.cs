using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedAdmissionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task GetOutstandingAsync_PermitsOfTwoInstances_ShowTheirUseAndOwnerToEveryInstance(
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
        await using var request = await a.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        await using var worker = await a.TryEnterAsync(ScimAdmissionUse.Worker, cancellationToken);
        await using var reservation = await b.EnterAsync(ScimAdmissionUse.SerialReservation, cancellationToken);

        // Act
        var seenByA = await a.GetOutstandingAsync(cancellationToken);
        var seenByB = await b.GetOutstandingAsync(cancellationToken);
        var beyond = await b.TryEnterAsync(ScimAdmissionUse.Worker, cancellationToken);

        // Assert
        Assert.NotNull(worker);
        Assert.Null(beyond);
        Assert.Equal(
            [ScimAdmissionUse.Request, ScimAdmissionUse.Worker, ScimAdmissionUse.SerialReservation],
            seenByB
                .Select(permit => permit.Use)
                .Order());

        Assert.Equal(seenByA.OrderBy(permit => permit.Id), seenByB.OrderBy(permit => permit.Id));
        var owners = seenByB
            .GroupBy(permit => permit.Owner)
            .Select(group => group
                .Select(permit => permit.Use)
                .Order()
                .ToArray())
            .OrderBy(uses => uses.Length)
            .ToArray();

        Assert.Equal(2, owners.Length);
        Assert.Equal([ScimAdmissionUse.SerialReservation], owners[0]);
        Assert.Equal([ScimAdmissionUse.Request, ScimAdmissionUse.Worker], owners[1]);
    }

    [Theory]
    [DatabaseLines]
    public async Task DisposeAsync_ReturnedWorkerPermit_LeavesTheOutstandingListOfEveryInstance(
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
        await a.ConfigureAsync(new ScimAdmissionOptions { Capacity = 2 }, cancellationToken);
        var worker = await a.EnterAsync(ScimAdmissionUse.Worker, cancellationToken);
        await using var reservation = await b.EnterAsync(ScimAdmissionUse.SerialReservation, cancellationToken);

        // Act
        await worker.DisposeAsync();

        // Assert
        var remaining = Assert.Single(await b.GetOutstandingAsync(cancellationToken));
        Assert.Equal(ScimAdmissionUse.SerialReservation, remaining.Use);
    }
}
