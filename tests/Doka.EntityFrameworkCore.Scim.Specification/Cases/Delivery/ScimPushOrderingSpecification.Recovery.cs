namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_ConfirmedReceivedItem_ReturnsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeConfirmedAsync();

        // Act
        var recovered = await lab.Store.RecoverAsync(
            ScimPushOrderingValues.PushLab.Current,
            false,
            ScimPushOrderingValues.PushLab.Received.Id,
            TimeSpan.FromDays(7),
            cancellationToken);

        // Assert
        Assert.NotNull(recovered);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeAsync_AfterTheAcknowledgment_PurgesOneItem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeConfirmedAsync();

        // Act
        var purged = await lab.Store.PurgeAsync(TimeSpan.Zero, 10, cancellationToken);

        // Assert
        Assert.Equal(1, purged);
    }

    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_ReceivedItemAfterThePurge_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReceivedPurgedAsync();

        // Act
        var recovered = await lab.Store.RecoverAsync(
            ScimPushOrderingValues.PushLab.Current,
            false,
            ScimPushOrderingValues.PushLab.Received.Id,
            TimeSpan.FromDays(7),
            cancellationToken);

        // Assert
        Assert.Null(recovered);
    }

    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_UnconfirmedFirstItemAfterThePurge_ReturnsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReceivedPurgedAsync();

        // Act
        var recovered = await lab.Store.RecoverAsync(
            ScimPushOrderingValues.PushLab.Feed,
            false,
            ScimPushOrderingValues.PushLab.First.Id,
            TimeSpan.Zero,
            cancellationToken);

        // Assert
        Assert.NotNull(recovered);
    }

    [Theory]
    [DatabaseLines]
    public async Task ProcessAsync_ReceivedItem_ReturnsTrue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReceivedPurgedAsync();

        // Act
        var processed = await lab.ProcessReceivedAsync();

        // Assert
        Assert.True(processed);
    }

    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_ProcessedItemAfterCleaning_ReturnsTheOriginal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeProcessedAsync();

        // Act
        var recovered = await lab.Store.RecoverAsync(
            ScimPushOrderingValues.PushLab.Current,
            true,
            ScimPushOrderingValues.PushLab.Received.Id,
            TimeSpan.Zero,
            cancellationToken);

        // Assert
        Assert.NotNull(recovered);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReleaseOriginalAsync_ProcessedItem_ReturnsTrue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeProcessedAsync();

        // Act
        var released = await lab.ReleaseOriginalAsync();

        // Assert
        Assert.True(released);
    }

    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_ReleasedOriginalWithinItsRetention_ReturnsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReleasedAsync();

        // Act
        var recovered = await lab.Store.RecoverAsync(
            ScimPushOrderingValues.PushLab.Current,
            true,
            ScimPushOrderingValues.PushLab.Received.Id,
            TimeSpan.FromDays(1),
            cancellationToken);

        // Assert
        Assert.NotNull(recovered);
    }

    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_ReleasedOriginalAfterCleaning_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReleasedCleanedAsync();

        // Act
        var recovered = await lab.Store.RecoverAsync(
            ScimPushOrderingValues.PushLab.Current,
            true,
            ScimPushOrderingValues.PushLab.Received.Id,
            TimeSpan.FromDays(1),
            cancellationToken);

        // Assert
        Assert.Null(recovered);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingAsync_ReleasedItemStagedAgain_ListsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await PushLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReleasedCleanedAsync();
        await lab.Store.StageAsync(
            ScimPushOrderingValues.PushLab.Current,
            true,
            ScimPushOrderingValues.PushLab.Received,
            PushLab.Digest,
            cancellationToken);

        // Act
        var pending = await lab.History.PendingAsync(ScimPushOrderingValues.PushLab.Current, 10, cancellationToken);

        // Assert
        Assert.Empty(pending);
    }
}
