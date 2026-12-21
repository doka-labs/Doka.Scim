using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Pushing a feed in dependency order with two workers, polling and acknowledging a later disclosure revision, and
/// recovering and releasing received items.
/// </summary>
public abstract partial class ScimPushOrderingSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimPushOrderingSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_ThreeStagedItems_StartsTheFirstItem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);

        // Act
        var active = await lab.FirstWorker.BeginAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Policy,
            cancellationToken);

        // Assert
        Assert.Equal(ScimPushOrderingValues.PushLab.First.Id, active?.Item.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_SecondWorkerWhileTheFirstItemIsActive_StartsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeActiveAsync();

        // Act
        var attempt = await lab.SecondWorker.BeginAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Policy,
            cancellationToken);

        // Assert
        Assert.Null(attempt);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_DependentItemBeforeItsPrerequisite_ReportsTheWait(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeActiveAsync();

        // Act
        var state = await lab.SecondWorker.InspectAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Dependent.Id,
            cancellationToken);

        // Assert
        Assert.True(state?.WaitingForPrerequisite);
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_RegroupedPolicyWhileTheFirstItemIsActive_StartsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeActiveAsync();

        // Act
        var attempt = await lab.SecondWorker.BeginAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Regrouped,
            cancellationToken);

        // Assert
        Assert.Null(attempt);
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_RegroupedPolicyAfterATransientFailure_StartsTheIndependentItem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeTransientAsync();

        // Act
        var unrelated = await lab.SecondWorker.BeginAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Regrouped,
            cancellationToken);

        // Assert
        Assert.Equal(ScimPushOrderingValues.PushLab.Independent.Id, unrelated?.Item.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_OldPolicyAfterTheIndependentItemWasConfirmed_StartsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeIndependentConfirmedAsync();

        // Act
        var attempt = await lab.FirstWorker.BeginAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Policy,
            cancellationToken);

        // Assert
        Assert.Null(attempt);
    }

    [Theory]
    [DatabaseLines]
    public async Task ApplyOrderProofAsync_WithoutEvidence_ReturnsFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeIndependentConfirmedAsync();

        // Act
        var applied = await lab.FirstWorker.ApplyOrderProofAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Dependent.Id,
            (_, _, _) => Task.FromResult<ScimPushOrderEvidence?>(null),
            cancellationToken);

        // Assert
        Assert.False(applied);
    }

    [Theory]
    [DatabaseLines]
    public async Task ApplyOrderProofAsync_EvidenceForThePrerequisite_ReturnsTrue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeIndependentConfirmedAsync();

        // Act
        var applied = await lab.ApplyProofAsync();

        // Assert
        Assert.True(applied);
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_AfterTheOrderProof_StartsTheDependentItem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeProvedAsync();

        // Act
        var last = await lab.SecondWorker.BeginAsync(
            ScimPushOrderingValues.PushLab.Feed,
            ScimPushOrderingValues.PushLab.Regrouped,
            cancellationToken);

        // Assert
        Assert.Equal(ScimPushOrderingValues.PushLab.Dependent.Id, last?.Item.Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeAsync_AfterTheConfirmations_PurgesAtLeastTheTwoConfirmedItems(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeDependentConfirmedAsync();

        // Act
        var purged = await lab.Store.PurgeAsync(TimeSpan.Zero, 10, cancellationToken);

        // Assert
        Assert.True(purged >= 2);
    }
}
