namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFdoDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines("missing")]
    [DatabaseLines("message")]
    [DatabaseLines("sequence")]
    [DatabaseLines("evidence")]
    public async Task DispatchAsync_ReceiptThatDoesNotProveTheImport_LeavesTheTransferUnconfirmed(
        int databaseLevel,
        int efLevel,
        string defect
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        lab.DeliveryOwner.CanRepeatUnknown = false;
        lab.DeliveryOwner.Receipt = receipt => WrongReceipt(receipt, defect);

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryState.Unknown, (await lab.ReadMessageAsync()).State);
        var transfer = await lab.ReadTransferAsync();
        Assert.Null(transfer.ConfirmedTicks);
        Assert.NotNull(transfer.Envelope);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OwnerFailsAndForbidsRepeats_HoldsTheMessageAsUnknown(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        lab.DeliveryOwner.CanRepeatUnknown = false;
        lab.DeliveryOwner.Fails = true;

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryState.Unknown, (await lab.ReadMessageAsync()).State);
        Assert.NotNull((await lab.ReadTransferAsync()).Envelope);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OwnerFailedAndAllowsRepeats_ImportsTheSameVoucherAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        lab.DeliveryOwner.Fails = true;
        await lab.DispatchAsync();
        lab.DeliveryOwner.Fails = false;
        lab.Settings.Clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(2, lab.DeliveryOwner.Imports.Count);
        Assert.Equal(lab.DeliveryOwner.Imports[0], lab.DeliveryOwner.Imports[1]);
    }

    private static ScimVerifiedTargetEffect? WrongReceipt(
        ScimVerifiedTargetEffect receipt,
        string defect
    ) => defect switch
    {
        "missing" => null,
        "message" => receipt with { MessageId = "another-message" },
        "sequence" => receipt with { Sequence = receipt.Sequence + 1 },
        "evidence" => receipt with { EvidenceId = Guid.Empty },
        _ => throw new ArgumentOutOfRangeException(nameof(defect), defect, null),
    };
}
