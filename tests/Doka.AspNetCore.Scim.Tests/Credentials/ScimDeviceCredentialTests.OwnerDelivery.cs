namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    [Fact]
    public async Task CreateAsync_FdoVoucherWithoutAProcessingRoute_Returns503WithoutTheVoucherAndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var service = Store(inventory.Db, Protection());

        // Act
        var error = await Record.ExceptionAsync(() => service.CreateAsync(
            s_scope,
            s_type,
            Body(Fdo, new { fdoVoucher = FirstVoucher }),
            cancellationToken));

        var rows = await SealedRowsAsync(inventory.Db, cancellationToken);
        var journal = await inventory
            .Db
            .Set<ScimJournalEntry>()
            .ToListAsync(cancellationToken);

        // Assert
        var missing = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, missing.Status);
        Assert.DoesNotContain("AQID", missing.Message, StringComparison.Ordinal);
        Assert.Empty(rows);
        Assert.Empty(journal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateAsync_FdoVoucherForATypeWithoutAnOwnerRoute_Returns503AndStagesNothing(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(
            custom,
            DeliveryStep.CreateOnUnboundType,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.CreateOnUnboundTypeAsync(cancellationToken));
        var transfers = await journey.TransfersAsync(cancellationToken);
        var journal = await journey
            .Db
            .Set<ScimJournalEntry>()
            .ToListAsync(cancellationToken);

        // Assert
        var missing = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, missing.Status);
        Assert.Empty(transfers);
        Assert.Empty(journal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostDevice_FdoVoucherForATypeWithAnOwnerRoute_Returns201AndStagesTheVoucherWithoutReturningIt(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(custom, DeliveryStep.Post, cancellationToken);

        // Act
        using var created = await journey.PostAsync(cancellationToken);
        var representation = await created.Content.ReadAsStringAsync(cancellationToken);
        var transfer = (await journey.TransfersAsync(cancellationToken)).Single();

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.DoesNotContain("fdoVoucher", representation, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AQID", representation, StringComparison.Ordinal);
        Assert.NotEmpty(Assert.IsType<byte[]>(transfer.Envelope, exactMatch: false));
        Assert.Null(transfer.ConfirmedTicks);
        Assert.Null(journey.Recipient.Voucher);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DispatchAsync_StagedVoucher_DeliversItAndErasesTheTransferCopyAfterConfirmedReceipt(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(custom, DeliveryStep.Dispatch, cancellationToken);

        // Act
        var progress = await journey.DispatchAsync(cancellationToken);
        var complete = (await journey.TransfersAsync(cancellationToken)).Single();
        var ciphertext = await CiphertextAsync(journey.Db, cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(FirstVoucher, journey.Recipient.Voucher);
        Assert.NotNull(complete.ConfirmedTicks);
        Assert.NotNull(complete.EvidenceId);
        Assert.Null(complete.Envelope);
        Assert.NotNull(ciphertext);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DispatchAsync_VoucherAlreadyConfirmed_ReportsIdle(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(
            custom,
            DeliveryStep.DispatchAgain,
            cancellationToken);

        // Act
        var progress = await journey.DispatchAsync(cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchDevice_ReplacementVoucherIsNotAVoucher_Returns400WithoutEchoingTheValue(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(
            custom,
            DeliveryStep.PatchInvalidVoucher,
            cancellationToken);

        // Act
        using var rejected = await journey.PatchVoucherAsync("{... voucher ...}", cancellationToken);
        var body = await rejected.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.DoesNotContain("{... voucher ...}", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DispatchAsync_ReplacementVoucherWasRejected_ReportsIdleAndStagesNoFurtherTransfer(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(
            custom,
            DeliveryStep.DispatchAfterInvalidVoucher,
            cancellationToken);

        // Act
        var progress = await journey.DispatchAsync(cancellationToken);
        var transfers = await journey
            .Db
            .Set<ScimFdoTransferRecord>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
        Assert.Equal(1, transfers);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchDevice_ReplacementVoucher_Returns200WithoutTheVoucherAndBeforeDeliveringIt(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(
            custom,
            DeliveryStep.PatchVoucher,
            cancellationToken);

        // Act
        using var updated = await journey.PatchVoucherAsync(SecondVoucher, cancellationToken);
        var json = await updated.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.DoesNotContain("fdoVoucher", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BAUG", json, StringComparison.Ordinal);
        Assert.Equal(FirstVoucher, journey.Recipient.Voucher);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetDevice_VoucherAttributeRequestedExplicitly_Returns200WithoutTheVoucher(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(
            custom,
            DeliveryStep.ReadVoucher,
            cancellationToken);

        // Act
        using var read = await journey.ReadVoucherAsync(cancellationToken);
        var json = await read.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.DoesNotContain("fdoVoucher", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BAUG", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DispatchAsync_ReplacementVoucherStaged_DeliversItAndLeavesBothTransfersConfirmedAndErased(
        bool custom
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DeliveryJourney.ArrangeAsync(
            custom,
            DeliveryStep.DispatchVoucher,
            cancellationToken);

        // Act
        var progress = await journey.DispatchAsync(cancellationToken);
        var erased = await journey
            .Db
            .Set<ScimFdoTransferRecord>()
            .CountAsync(row => row.ConfirmedTicks != null && row.Envelope == null, cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(SecondVoucher, journey.Recipient.Voucher);
        Assert.Equal(2, erased);
    }

    private enum DeliveryStep
    {
        CreateOnUnboundType,
        Post,
        Dispatch,
        DispatchAgain,
        PatchInvalidVoucher,
        DispatchAfterInvalidVoucher,
        PatchVoucher,
        ReadVoucher,
        DispatchVoucher,
    }
}
