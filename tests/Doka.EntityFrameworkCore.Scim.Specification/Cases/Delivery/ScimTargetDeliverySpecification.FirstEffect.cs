namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTargetDeliverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_NoFirstEffectPinned_IsPermanent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);

        // Act
        var result = await pin.DeliverAsync(pin.First, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Permanent, result.Outcome);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_FirstEffectPinnedToAnotherMessage_IsPermanent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await pin.DeliverAsync(pin.First, TestCancellationToken);
        pin.Pin = "different";

        // Act
        var result = await pin.DeliverAsync(pin.First, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Permanent, result.Outcome);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_CancelledDuringTheFirstEffectCheck_ThrowsAndAppliesNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await pin.DeliverAsync(pin.First, TestCancellationToken);
        pin.Pin = "different";
        await pin.DeliverAsync(pin.First, TestCancellationToken);
        pin.Pin = pin.First.MessageId;
        pin.Cancel = true;

        // Act
        var error = await Record.ExceptionAsync(() => pin.DeliverAsync(pin.First, pin.CancellationToken));

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        await using var before = pin.Targets.CreateDbContext();
        Assert.Empty(
            await before
                .Accounts
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));

        Assert.Empty(
            await before
                .Set<ScimTargetProofRow>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_FirstEffectPinnedToTheMessage_ChecksOnceAndConfirms(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await pin.ArrangeRefusedAttemptsAsync(TestCancellationToken);
        var checks = pin.Checks;

        // Act
        var result = await pin.DeliverAsync(pin.First, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Confirmed, result.Outcome);
        Assert.Equal(checks + 1, pin.Checks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_ReplayOfTheConfirmedMessageWithoutPin_ConfirmsWithoutCheckingAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await pin.ArrangeConfirmedAsync(TestCancellationToken);
        pin.Pin = null;
        var checks = pin.Checks;

        // Act
        var result = await pin.DeliverAsync(pin.First, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Confirmed, result.Outcome);
        Assert.Equal(checks, pin.Checks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_ReplayOfTheConfirmedMessageWithADeniedField_IsPermanentWithoutCheckingAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await pin.ArrangeConfirmedAsync(TestCancellationToken);
        pin.Pin = null;
        await pin.DeliverAsync(pin.First, TestCancellationToken);
        pin.Projection.DeniedField = pin.Field;
        var checks = pin.Checks;

        // Act
        var result = await pin.DeliverAsync(pin.First, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Permanent, result.Outcome);
        Assert.Equal(checks, pin.Checks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_NextMessageWithoutPin_ChecksAgainAndIsPermanent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await pin.ArrangeReplaysAsync(TestCancellationToken);
        var checks = pin.Checks;

        // Act
        var result = await pin.DeliverAsync(pin.Next, TestCancellationToken);

        // Assert
        Assert.Equal(ScimTargetOutcome.Permanent, result.Outcome);
        Assert.Equal(checks + 1, pin.Checks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_NextMessageRefused_KeepsOnlyTheFirstProofAndAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await pin.ArrangeReplaysAsync(TestCancellationToken);

        // Act
        await pin.DeliverAsync(pin.Next, TestCancellationToken);

        // Assert
        await using var after = pin.Targets.CreateDbContext();
        Assert.Single(
            await after
                .Set<ScimTargetProofRow>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));

        Assert.Single(
            await after
                .Accounts
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task DeliverAsync_EveryFirstEffectCheck_RunsInsideTheRecipientTransaction(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var pin = await FirstEffectPin.StartAsync(Server, databaseLevel, efLevel, TestCancellationToken);
        await pin.ArrangeReplaysAsync(TestCancellationToken);

        // Act
        await pin.DeliverAsync(pin.Next, TestCancellationToken);

        // Assert
        Assert.DoesNotContain(false, pin.InsideTransaction);
    }

    /// <summary>
    /// A fenced recipient whose first effect for a resource needs a pin on the message; the check records whether it
    /// ran inside the recipient transaction and can cancel the delivery while it runs.
    /// </summary>
    private sealed class FirstEffectPin : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly ScimTestDatabase _database;
        private readonly JsonElement _fields;
        private readonly List<bool> _insideTransaction = [];

        private FirstEffectPin(
            ScimTestDatabase database,
            Action<DbContextOptionsBuilder<TargetDb>> extend,
            CancellationToken cancellationToken
        )
        {
            _database = database;
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Targets = new TargetFactory(database, QueryTrackingBehavior.TrackAll, extend);
            Projection = new TargetProjection { CheckFirstEffect = CheckAsync };
            Sink = new EfScimFencedTarget<TargetDb>(Targets, Projection);
            _fields = JsonSerializer.SerializeToElement(new Dictionary<string, bool> { [Field] = true });
        }

        internal string Field { get; } = ScimIdentitySchemas.User.Id + ":active";

        internal ScimTargetOperation First { get; } = new(
            "first",
            "tenant",
            "idp",
            "app",
            "User",
            "resource",
            null,
            "private-mapping",
            1,
            1,
            "import-1",
            false,
            "json");

        internal ScimTargetOperation Next => First with
        {
            MessageId = "second",
            Sequence = 2,
            OperationId = "import-2",
        };

        internal TargetFactory Targets { get; }

        internal TargetProjection Projection { get; }

        internal EfScimFencedTarget<TargetDb> Sink { get; }

        /// <summary>Gets or sets the message the first effect is pinned to.</summary>
        internal string? Pin { get; set; }

        /// <summary>Gets or sets whether the next check cancels the delivery while it runs.</summary>
        internal bool Cancel { get; set; }

        internal int Checks { get; private set; }

        internal IReadOnlyList<bool> InsideTransaction => _insideTransaction;

        /// <summary>Gets the token the check cancels.</summary>
        internal CancellationToken CancellationToken => _cancellation.Token;

        public async ValueTask DisposeAsync()
        {
            Targets.Dispose();
            _cancellation.Dispose();
            await _database.DisposeAsync();
        }

        internal static Task<FirstEffectPin> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            CancellationToken cancellationToken
        ) => StartAsync(server, databaseLevel, efLevel, _ => { }, cancellationToken);

        /// <summary>Starts a pin whose target context options a test extends.</summary>
        internal static async Task<FirstEffectPin> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            Action<DbContextOptionsBuilder<TargetDb>> extend,
            CancellationToken cancellationToken
        ) => new(await server.CreateAsync(databaseLevel, efLevel, cancellationToken), extend, cancellationToken);

        internal Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Sink.DeliverAsync(operation, _fields, cancellationToken);

        /// <summary>Repairs the first message by delivering its values again.</summary>
        internal Task<ScimRepairProof?> RepairAsync(
            CancellationToken cancellationToken
        ) => Sink.RepairAsync(
            new ScimRepairRequest(
                "recovery",
                First,
                First,
                "1",
                1,
                ScimRepairMethod.Redeliver,
                null),
            [new ScimRepairItem(First, _fields)],
            cancellationToken);

        /// <summary>Delivers without a pin, with a pin on another message and cancelled during the check.</summary>
        internal async Task ArrangeRefusedAttemptsAsync(
            CancellationToken cancellationToken
        )
        {
            await DeliverAsync(First, cancellationToken);
            Pin = "different";
            await DeliverAsync(First, cancellationToken);
            Pin = First.MessageId;
            Cancel = true;
            _ = await Record.ExceptionAsync(() => DeliverAsync(First, CancellationToken));
            Cancel = false;
        }

        internal async Task ArrangeConfirmedAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeRefusedAttemptsAsync(cancellationToken);
            await DeliverAsync(First, cancellationToken);
        }

        /// <summary>Confirms the first message and replays it without a pin and with a denied field.</summary>
        internal async Task ArrangeReplaysAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeConfirmedAsync(cancellationToken);
            Pin = null;
            await DeliverAsync(First, cancellationToken);
            Projection.DeniedField = Field;
            await DeliverAsync(First, cancellationToken);
            Projection.DeniedField = null;
        }

        private Task<bool> CheckAsync(
            TargetDb context,
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        )
        {
            _insideTransaction.Add(context.Database.CurrentTransaction is not null);
            Checks++;
            if (Cancel)
            {
                _cancellation.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return Task.FromResult(Pin == operation.MessageId);
        }
    }
}
