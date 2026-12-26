namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFdoDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_PendingVoucherInANoTrackingHost_ConfirmsTheTransfer(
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
            new ScimFdoLabSettings { Tracking = QueryTrackingBehavior.NoTracking });

        await lab.ArrangeCreatedAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.NotNull(transfer.ConfirmedTicks);
        Assert.Null(transfer.Envelope);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_VoucherReplacedBeforeDelivery_ErasesOnlyTheOldCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        var created = await lab.ArrangeCreatedAsync();
        lab.Settings.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        await lab.ReplaceVoucherAsync(created);

        // Assert
        Assert.Collection(
            await lab.ReadTransfersAsync(),
            old => Assert.Equal((true, "voucher-withdrawn"), (old.Envelope is null, old.ErasureReason)),
            current => Assert.Equal((false, null), (current.Envelope is null, current.ErasureReason)));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_DeviceWithAnUndeliveredVoucher_ErasesTheCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        var created = await lab.ArrangeCreatedAsync();

        // Act
        await lab.DeleteAsync(created);

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.Null(transfer.Envelope);
        Assert.Equal("voucher-withdrawn", transfer.ErasureReason);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_VoucherReplacedBeforeDelivery_EndsTheOldMessageAndDeliversTheNewVoucher(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        var created = await lab.ArrangeCreatedAsync();
        var old = (await lab.ReadMessageAsync()).Id;
        await lab.ReplaceVoucherAsync(created);

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        var message = await lab.ReadMessageAsync(old);
        Assert.Equal((ScimDeliveryState.Cancelled, "withdrawn"), (message.State, message.OutcomeReason));
        Assert.Equal(
            ScimFdoDeliveryLab.NextVoucher,
            Assert.Single(lab.DeliveryOwner.Imports)
                .Voucher);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ReplacedVoucherOlderThanTheMaximumAge_EndsTheOldMessageWithoutARecovery(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var settings = new ScimFdoLabSettings();
        await using var lab = await StartAsync(
            database,
            cancellationToken,
            settings with { Delivery = settings.Delivery with { MaximumAge = TimeSpan.FromMinutes(1) } });

        var created = await lab.ArrangeCreatedAsync();
        var old = (await lab.ReadMessageAsync()).Id;
        lab.Settings.Clock.Advance(TimeSpan.FromMinutes(2));
        await lab.ReplaceVoucherAsync(created);

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        var message = await lab.ReadMessageAsync(old);
        Assert.Equal(
            (ScimDeliveryState.Cancelled, "withdrawn", null),
            (message.State, message.OutcomeReason, message.RecoveryId));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_VoucherWrittenAgainAfterItsTransferExpired_DeliversTheNewVoucher(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        var created = await lab.ArrangeCreatedAsync();
        lab.ArrangeExpired();
        await lab.DispatchAsync();
        await lab.ReplaceVoucherAsync(created);

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(
            ScimFdoDeliveryLab.NextVoucher,
            Assert.Single(lab.DeliveryOwner.Imports)
                .Voucher);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TransferPastTheMaximumAgeOfAnOwnerThatRecovers_AsksTheOwnerForTheRepair(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var settings = new ScimFdoLabSettings { OwnerRecovers = true };
        await using var lab = await StartAsync(
            database,
            cancellationToken,
            settings with
            {
                Delivery = settings.Delivery with
                {
                    AutomaticRecovery = true,
                    MaximumAge = TimeSpan.FromMinutes(1),
                },
            });

        await lab.ArrangeCreatedAsync();
        lab.Settings.Clock.Advance(TimeSpan.FromMinutes(2));

        // Act
        await lab.DispatchAsync();

        // Assert
        var owner = Assert.IsType<ScimFdoDeliveryLab.RecoveringOwner>(lab.DeliveryOwner);
        Assert.Equal(
            (await lab.ReadMessageAsync()).Id,
            Assert.Single(owner.Repairs)
                .First.MessageId);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_VoucherReplacedAfterAnUnknownImport_HoldsTheNewVoucherForARepair(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();
        var created = await lab.CreateAsync(ScimFdoDeliveryLab.Scope);
        lab.DeliveryOwner.CanRepeatUnknown = false;
        lab.DeliveryOwner.Outcome = ScimTargetOutcome.Unknown;
        await lab.DispatchAsync();
        lab.DeliveryOwner.Outcome = ScimTargetOutcome.Confirmed;
        await lab.ReplaceVoucherAsync(created);

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        Assert.Equal(
            ScimFdoDeliveryLab.Voucher,
            Assert.Single(lab.DeliveryOwner.Imports)
                .Voucher);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_MessageReconciled_ErasesTheCopyWithTheProof(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeUnknownWithoutRepeatAsync();
        await lab.ArrangeReconciledAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.Null(transfer.Envelope);
        Assert.Equal("reconciled", transfer.ErasureReason);
        Assert.NotNull(transfer.ConfirmedTicks);
        Assert.Equal(lab.DeliveryOwner.Proof.ToString("N"), transfer.EvidenceId);
    }

    [Theory]
    [DatabaseLines(ScimDeliveryState.Superseded)]
    [DatabaseLines(ScimDeliveryState.Cancelled)]
    public async Task DispatchAsync_MessageRetiredByARecovery_ErasesTheCopyWithoutAConfirmation(
        int databaseLevel,
        int efLevel,
        ScimDeliveryState state
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        await lab.ArrangeMessageStateAsync(state);

        // Act
        await lab.DispatchAsync();

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.Null(transfer.Envelope);
        Assert.Equal("retired", transfer.ErasureReason);
        Assert.NotNull(transfer.EndedTicks);
        Assert.Null(transfer.ConfirmedTicks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ConfirmedTransferPastTheRetention_RemovesIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeDeliveredAsync();
        lab.Settings.Clock.Advance(TimeSpan.FromDays(91));

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Empty(await lab.ReadTransfersAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ConfirmedTransferWithinTheRetention_KeepsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeDeliveredAsync();
        lab.Settings.Clock.Advance(TimeSpan.FromDays(89));

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Single(await lab.ReadTransfersAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ConfirmedTransferPastAShorterRetention_RemovesIt(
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
            new ScimFdoLabSettings { Retention = TimeSpan.FromDays(1) });

        await lab.ArrangeDeliveredAsync();
        lab.Settings.Clock.Advance(TimeSpan.FromDays(2));

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Empty(await lab.ReadTransfersAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RetiredTransferPastTheRetention_RemovesIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        await lab.ArrangeMessageStateAsync(ScimDeliveryState.Cancelled);
        await lab.DispatchAsync();
        lab.Settings.Clock.Advance(TimeSpan.FromDays(91));

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Empty(await lab.ReadTransfersAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ExpiredTransferWithAnOpenMessagePastTheRetention_KeepsTheRowWithoutTheCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        lab.ArrangeExpired();
        await lab.DispatchAsync();
        lab.Settings.Clock.Advance(TimeSpan.FromDays(200));

        // Act
        await lab.DispatchAsync();

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.Null(transfer.Envelope);
        Assert.Null(transfer.EndedTicks);
        Assert.Equal((await lab.ReadMessageAsync()).OperationId, transfer.OperationId);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_TwoWorkersCleanTheSameTransfer_BothFinishAndEraseTheCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        await lab.ArrangeMessageStateAsync(ScimDeliveryState.Cancelled);
        lab.ArrangeExpired();

        // Act
        var progress = await Task.WhenAll(lab.DispatchAsync(), lab.DispatchAsync());

        // Assert
        Assert.Equal([ScimDeliveryProgress.Idle, ScimDeliveryProgress.Idle], progress);
        Assert.Null((await lab.ReadTransferAsync()).Envelope);
    }
}
