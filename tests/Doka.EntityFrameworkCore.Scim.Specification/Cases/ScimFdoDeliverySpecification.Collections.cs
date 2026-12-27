using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Two collections of one source that share the owner and the mapping keep their transfers apart.</summary>
public abstract partial class ScimFdoDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task DispatchAsync_OtherCollectionHasAnOpenTransfer_LeavesItUnchanged(
        int databaseLevel,
        int efLevel,
        bool second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken, TwoCollections());
        await lab.ArrangeInterruptedAsync();
        var created = await lab.CreateAsync(ScimFdoDeliveryLab.Scope, second);

        // Act
        var progress = await lab.DispatchAsync(!second);

        // Assert
        var transfer = await lab.ReadTransferAsync(created);
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        Assert.NotNull(transfer.Envelope);
        Assert.Equal((null, null, 1L), (transfer.EndedTicks, transfer.ErasureReason, transfer.Revision));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task DispatchAsync_AfterThePassOfTheOtherCollection_DeliversTheVoucher(
        int databaseLevel,
        int efLevel,
        bool second
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken, TwoCollections());
        await lab.ArrangeInterruptedAsync();
        var created = await lab.CreateAsync(ScimFdoDeliveryLab.Scope, second);
        await lab.DispatchAsync(!second);

        // Act
        var progress = await lab.DispatchAsync(second);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(
            ScimFdoDeliveryLab.Voucher,
            Assert.Single(lab.DeliveryOwner.Imports)
                .Voucher);

        Assert.Equal("confirmed", (await lab.ReadTransferAsync(created)).ErasureReason);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ShorterLifetimeEnded_BlocksOnlyTheTransferOfItsCollection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(
            database,
            cancellationToken,
            TwoCollections(new ScimFdoLabCollection(TimeSpan.FromHours(1))));

        var open = await lab.ArrangeCreatedAsync();
        var expired = await lab.CreateAsync(ScimFdoDeliveryLab.Scope, true);
        lab.Settings.Clock.Advance(TimeSpan.FromHours(2));

        // Act
        await lab.DispatchAsync(true);

        // Assert
        Assert.Equal("transfer-expired", (await lab.ReadTransferAsync(expired)).ErasureReason);
        Assert.Equal(ScimDeliveryState.Blocked, (await lab.ReadMessageAsync(expired)).State);
        var other = await lab.ReadTransferAsync(open);
        Assert.NotNull(other.Envelope);
        Assert.Null(other.EndedTicks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ShorterRetentionEnded_RemovesOnlyTheTransferOfItsCollection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(
            database,
            cancellationToken,
            TwoCollections(new ScimFdoLabCollection(Retention: TimeSpan.FromDays(1))));

        var kept = await lab.ArrangeDeliveredAsync();
        await lab.CreateAsync(ScimFdoDeliveryLab.Scope, true);
        var delivered = await lab.DispatchAsync(true);
        lab.Settings.Clock.Advance(TimeSpan.FromDays(2));

        // Act
        await lab.DispatchAsync(true);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, delivered);
        var remaining = Assert.Single(await lab.ReadTransfersAsync());
        Assert.Equal((await lab.ReadTransferAsync(kept)).OperationId, remaining.OperationId);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_VoucherReplacedBeforeAPassOfTheOtherCollection_DeliversTheNewVoucher(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken, TwoCollections());
        await lab.ArrangeInterruptedAsync();
        var created = await lab.CreateAsync(ScimFdoDeliveryLab.Scope, true);
        await lab.ReplaceVoucherAsync(created, true);
        await lab.DispatchAsync();

        // Act
        var progress = await lab.DispatchAsync(true);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(
            ScimFdoDeliveryLab.NextVoucher,
            Assert.Single(lab.DeliveryOwner.Imports)
                .Voucher);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OtherCollectionCleansDuringTheImport_ConfirmsTheTransfer(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var other = await StartAsync(database, cancellationToken, TwoCollections());
        var duringImport = new List<byte[]?>();
        await using var lab = await StartAsync(
            database,
            cancellationToken,
            TwoCollections() with { Importing = CleanOtherCollection(other, duringImport) });

        var created = await lab.ArrangeCreatedAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.NotNull(Assert.Single(duringImport));
        Assert.Equal("confirmed", (await lab.ReadTransferAsync(created)).ErasureReason);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TransferWithoutAProvenRoute_BlocksItWithoutAnImport(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        await lab.ArrangeUnassignedAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Blocked, "transfer-unassigned"), (message.State, message.OutcomeReason));
        Assert.Empty(lab.DeliveryOwner.Imports);
        Assert.Null((await lab.ReadTransferAsync()).EndedTicks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_DeviceWithATransferWithoutAProvenRoute_ErasesTheCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        var created = await lab.ArrangeCreatedAsync();
        await lab.ArrangeUnassignedAsync();

        // Act
        await lab.DeleteAsync(created);

        // Assert
        Assert.Null((await lab.ReadTransferAsync()).Envelope);
    }

    private static ScimFdoLabSettings TwoCollections(
        ScimFdoLabCollection? second = null
    ) => new() { Second = second ?? new ScimFdoLabCollection() };

    /// <summary>Lets the other collection run a pass while the owner imports, and records the copy it leaves.</summary>
    private static Func<int, CancellationToken, Task<ScimFdoOwnerResult?>> CleanOtherCollection(
        ScimFdoDeliveryLab other,
        List<byte[]?> envelopes
    ) => async (_, _) =>
    {
        await other.DispatchAsync(true);
        envelopes.Add((await other.ReadTransferAsync()).Envelope);

        return null;
    };
}
