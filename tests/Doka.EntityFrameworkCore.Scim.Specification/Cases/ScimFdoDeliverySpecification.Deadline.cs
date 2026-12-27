namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFdoDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_DefaultRoute_StoresAcceptanceDeadlineAndPolicy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();
        var accepted = lab.Settings.Clock.GetUtcNow();

        // Act
        await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.InRange(
            transfer.AcceptedTicks,
            accepted.UtcTicks,
            lab.Settings.Clock.GetUtcNow()
                .UtcTicks);

        Assert.Equal(
            TimeSpan.FromHours(24)
                .Ticks,
            transfer.ExpiresTicks - transfer.AcceptedTicks);

        Assert.Equal("1", transfer.PolicyRevision);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CustomLifetimeAndPolicy_StoresBothWithTheTransfer(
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
            new ScimFdoLabSettings
            {
                Lifetime = TimeSpan.FromHours(2),
                Delivery = new ScimDeliveryOptions { PolicyRevision = "policy-7" },
            });

        await lab.ArrangeInterruptedAsync();

        // Act
        await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.Equal(
            TimeSpan.FromHours(2)
                .Ticks,
            transfer.ExpiresTicks - transfer.AcceptedTicks);

        Assert.Equal("policy-7", transfer.PolicyRevision);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_RetryAfterAKeyRotation_ConfirmsUnderTheOriginalDeadline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeUnknownAsync();
        var deadline = (await lab.ReadTransferAsync()).ExpiresTicks;
        lab.Settings.Keys.Rotate();
        lab.Settings.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(deadline, (await lab.ReadTransferAsync()).ExpiresTicks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeadlinePassed_BlocksTheMessageAsExpiredWithoutAnImport(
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

        // Act
        await lab.DispatchAsync();

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Blocked, "transfer-expired"), (message.State, message.OutcomeReason));
        Assert.Empty(lab.DeliveryOwner.Imports);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    public async Task DispatchAsync_DeadlinePassed_ErasesTheCopyWithItsReason(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(
            database,
            cancellationToken,
            new ScimFdoLabSettings { Tracking = tracking });

        await lab.ArrangeCreatedAsync();
        lab.ArrangeExpired();

        // Act
        await lab.DispatchAsync();

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.Null(transfer.Envelope);
        Assert.Equal("transfer-expired", transfer.ErasureReason);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_DeadlinePassedAfterAnUnknownImport_KeepsTheOutcomeUnknown(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeUnknownAsync();
        lab.ArrangeExpired();

        // Act
        await lab.DispatchAsync();

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Unknown, "transfer-expired"), (message.State, message.OutcomeReason));
        Assert.True(message.Uncertain);
        Assert.Null((await lab.ReadTransferAsync()).ConfirmedTicks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_NewVoucherAfterAnUnknownImportExpired_WaitsForTheRepair(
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
        await lab.ArrangeUnknownImportExpiredAsync();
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
    public async Task DispatchAsync_UnknownExpiredImportReconciled_DeliversTheNewVoucher(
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
        await lab.ArrangeUnknownImportExpiredAsync();
        await lab.ReplaceVoucherAsync(created);
        await lab.ArrangeReconciledAsync();

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(ScimFdoDeliveryLab.NextVoucher, lab.DeliveryOwner.Imports[^1].Voucher);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OwnerRefusesTheVoucher_BlocksTheMessageAsPermanent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        lab.DeliveryOwner.Outcome = ScimTargetOutcome.Permanent;

        // Act
        await lab.DispatchAsync();

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Blocked, "permanent"), (message.State, message.OutcomeReason));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OwnerNoLongerAuthorized_BlocksTheMessageForAuthorization(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        lab.DeliveryOwner.Authorized = false;

        // Act
        await lab.DispatchAsync();

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Blocked, "authorization"), (message.State, message.OutcomeReason));
        Assert.Empty(lab.DeliveryOwner.Imports);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_KeysLost_BlocksTheMessageAsUnreadable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        lab.Settings.Keys.Lose();

        // Act
        await lab.DispatchAsync();

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Blocked, "transfer-unreadable"), (message.State, message.OutcomeReason));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_CopyGone_BlocksTheMessageAsMissing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        await lab.ArrangeCopyGoneAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Blocked, "transfer-missing"), (message.State, message.OutcomeReason));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_KeysRevoked_BlocksTheMessageAsUnreadable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        lab.Settings.Keys.Revoke();

        // Act
        await lab.DispatchAsync();

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Blocked, "transfer-unreadable"), (message.State, message.OutcomeReason));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_KeysRestoredFromTheBackup_HandsTheVoucherToTheOwner(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        var backup = lab.Settings.Keys.Lose();
        lab.Settings.Keys.Restore(backup);

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Equal(
            ScimFdoDeliveryLab.Voucher,
            Assert.Single(lab.DeliveryOwner.Imports)
                .Voucher);
    }
}
