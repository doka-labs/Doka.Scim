namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Delivery of FDO ownership vouchers on the engine of the test application.</summary>
public abstract partial class ScimFdoDeliverySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimFdoDeliverySpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines("another", "network")]
    [DatabaseLines("tenant", "other")]
    public async Task CreateAsync_FdoDeviceOutsideTheOwnerRoute_Returns503(
        int databaseLevel,
        int efLevel,
        string tenant,
        string source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        var scope = new ScimProvisioningScope(tenant, source, ScimFdoDeliveryLab.Scope.ActorId);

        // Act
        var error = await lab.TryCreateAsync(scope);

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FirstCommitInterrupted_ThrowsTheInterruption(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);

        // Act
        var error = await lab.TryCreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        Assert.IsType<IOException>(error);
        Assert.True(lab.Interruption.Fired);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FirstCommitInterrupted_LeavesNoRows(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);

        // Act
        await lab.TryCreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var counts = await lab.CountRowsAsync();
        Assert.Equal([0, 0, 0, 0, 0], counts);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FdoDevice_HidesTheVoucher(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();

        // Act
        var created = await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        Assert.DoesNotContain("fdoVoucher", created.Resource.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FdoDevice_RecordsTheTransferForTheOwnerRoute(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();

        // Act
        var created = await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var transfer = await lab.ReadTransferAsync();
        Assert.Equal(
            (ScimFdoDeliveryLab.Scope.TenantId, ScimFdoDeliveryLab.Scope.SourceId, created
                .Resource
                .GetProperty("id")
                .GetString()),
            (transfer.Tenant, transfer.Source, transfer.ResourceId));

        Assert.Equal(("fdo-owner", "voucher", 2L), (transfer.Owner, transfer.Mapping, transfer.Generation));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FdoDevice_BindsTransferCredentialAndMessageToTheJournalOperation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();

        // Act
        await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var journal = await lab.ReadJournalAsync();
        Assert.Equal(journal.OperationId, (await lab.ReadTransferAsync()).OperationId);
        Assert.Equal(journal.OperationId, (await lab.ReadCredentialAsync()).AssignmentId);
        Assert.Equal(journal.OperationId, (await lab.ReadMessageAsync()).OperationId);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FdoDevice_KeepsTheVoucherOutOfTheJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();

        // Act
        await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var journal = await lab.ReadJournalAsync();
        Assert.DoesNotContain(ScimFdoDeliveryLab.VoucherBody, journal.ReleasedValues, StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FdoDevice_SealsTheVoucherInTheTransferEnvelope(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();

        // Act
        await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var transfer = await lab.ReadTransferAsync();
        var envelope = Assert.IsType<byte[]>(transfer.Envelope);
        Assert.NotEmpty(envelope);
        Assert.Equal(
            -1,
            envelope
                .AsSpan()
                .IndexOf("AQIDBAUG"u8));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FdoDevice_SealsTheVoucherInTheCredential(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();

        // Act
        await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var credential = await lab.ReadCredentialAsync();
        Assert.NotEmpty(credential.Ciphertext);
        Assert.Equal(
            -1,
            credential
                .Ciphertext
                .AsSpan()
                .IndexOf("AQIDBAUG"u8));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FdoDevice_QueuesAnEmptyPendingMessageWithoutDelivering(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeInterruptedAsync();

        // Act
        await lab.CreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        var message = await lab.ReadMessageAsync();
        Assert.Equal((ScimDeliveryState.Pending, "{}"), (message.State, message.Payload));
        Assert.Null((await lab.ReadTransferAsync()).ConfirmedTicks);
        Assert.Empty(lab.DeliveryOwner.Imports);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_PendingVoucher_ConfirmsThenIdles(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();

        // Act
        // WHY: The second dispatch shows that the confirmed message left the outbox, so both run in order.
        var first = await lab.DispatchAsync();
        var second = await lab.DispatchAsync();

        // Assert
        Assert.Equal((ScimDeliveryProgress.Confirmed, ScimDeliveryProgress.Idle), (first, second));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_PendingVoucher_HandsTheCommittedVoucherToTheOwnerOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();
        var message = await lab.ReadMessageAsync();

        // Act
        // WHY: The second dispatch must not import the voucher again, so both run in order.
        await lab.DispatchAsync();
        await lab.DispatchAsync();

        // Assert
        Assert.Equal([(message.Id, ScimFdoDeliveryLab.Voucher)], lab.DeliveryOwner.Imports);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_PendingVoucher_ConfirmsTheTransferWithTheOwnerProof(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        var completed = await lab.ReadTransferAsync();
        Assert.NotNull(completed.ConfirmedTicks);
        Assert.Equal(lab.DeliveryOwner.Proof.ToString("N"), completed.EvidenceId);
        Assert.Null(completed.Envelope);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_PendingVoucher_ConfirmsTheMessage(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        await lab.ArrangeCreatedAsync();

        // Act
        await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryState.Confirmed, (await lab.ReadMessageAsync()).State);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_DeliveredDevice_HidesTheVoucher(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await StartAsync(database, cancellationToken);
        var created = await lab.ArrangeDeliveredAsync();
        var id = created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The device has no id.");

        // Act
        var read = await lab.ReadAsync(id);

        // Assert
        var resource = Assert
            .IsType<ScimResourceSnapshot>(read)
            .Resource
            .GetRawText();

        Assert.DoesNotContain("fdoVoucher", resource, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ScimFdoDeliveryLab.VoucherBody, resource, StringComparison.Ordinal);
    }

    private static Task<ScimFdoDeliveryLab> StartAsync(
        ScimTestDatabase database,
        CancellationToken cancellationToken,
        ScimFdoLabSettings? settings = null
    ) => ScimFdoDeliveryLab.StartAsync(builder => database.UseScim(builder, "Device_"), cancellationToken, settings);
}
