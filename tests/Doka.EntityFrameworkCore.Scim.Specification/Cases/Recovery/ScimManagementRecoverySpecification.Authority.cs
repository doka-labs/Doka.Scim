namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManagementRecoverySpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PreviewAsync_MutatingPreview_ReportsTheEffectsWithoutApplyingThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        run.Area.MutatePreview = true;

        // Act
        var preview = await run.Service.PreviewAsync(Scope, run.First, TestCancellationToken);

        // Assert
        Assert.Equal(["profile.department"], preview.Effects);
        Assert.All(
            await run
                .Db
                .Targets
                .AsNoTracking()
                .ToArrayAsync(TestCancellationToken),
            row => Assert.Equal(0, row.Applied));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_BeforeTheIntentIsAccepted_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.Previewed);

        // Act
        var progress = await run.Service.ReadAsync(Scope, run.Intent.OperationId, TestCancellationToken);

        // Assert
        Assert.Empty(progress);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_SameIntentWithReorderedTargets_IsAcceptedAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.Accepted);

        // Act
        var error = await Record.ExceptionAsync(() => run.Service.AcceptAsync(
            Scope,
            run.Intent with { Targets = [run.Second, run.First] },
            TestCancellationToken));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task AcceptAsync_SameOperationWithAnotherReason_Returns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.ReorderedAccepted);

        // Act
        var error = await Record.ExceptionAsync(() => run.Service.AcceptAsync(
            Scope,
            run.Intent with { ReasonCode = "changed" },
            TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_AuthorityWithdrawn_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.ConflictRefused);
        run.Area.Allowed = false;

        // Act
        var error = await Record.ExceptionAsync(() => run.AdvanceAsync(run.First));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_PriorEffectsNotFenced_BlocksOnTheUnresolvedEffects(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.Forbidden);
        (run.Area.Allowed, run.Area.Fenced) = (true, false);

        // Act
        var progress = await run.AdvanceAsync(run.First);

        // Assert
        Assert.Equal("prior-effects-unresolved", progress.Blocker);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_PriorEffectsFenced_AwaitsTheProjection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.Unfenced);
        run.Area.Fenced = true;

        // Act
        var progress = await run.AdvanceAsync(run.First);

        // Assert
        Assert.Equal(ScimResumeState.AwaitingProjection, progress.State);
    }

    [Theory]
    [DatabaseLines(false, 0)]
    [DatabaseLines(true, 2)]
    public async Task ReadAsync_ResumedContext_ShowsTheOperationOnlyToItsOwnSource(
        int databaseLevel,
        int efLevel,
        bool ownSource,
        int expected
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.Resumed);

        // Act
        var progress = await run.Service.ReadAsync(
            ownSource
                ? Scope
                : new ScimProvisioningScope("company", "csv", "delegated-admin"),
            run.Intent.OperationId,
            TestCancellationToken);

        // Assert
        Assert.Equal(expected, progress.Count);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_ResumedContext_KeepsTheIndependentSecondTargetAccepted(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.Resumed);

        // Act
        var progress = await run.Service.ReadAsync(Scope, run.Intent.OperationId, TestCancellationToken);

        // Assert
        Assert.Equal(
            ScimResumeState.Accepted,
            progress.Single(item => item.Target == run.Second)
                .State);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ReplacedIncarnation_BlocksOnTheIncarnation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.Resumed);
        run.Area.Incarnation = "replacement";

        // Act
        var progress = await run.AdvanceAsync(run.First);

        // Assert
        Assert.Equal("target-incarnation", progress.Blocker);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ProofOfAnotherOperation_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.IncarnationBlocked);
        (run.Area.Incarnation, run.Area.ForeignProof) = (run.First.Incarnation, true);

        // Act
        var error = await Record.ExceptionAsync(() => run.AdvanceAsync(run.First));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_MatchingProof_ConfirmsAndAppliesOnlyTheFirstTarget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.ForeignProofRefused);
        run.Area.ForeignProof = false;

        // Act
        var progress = await run.AdvanceAsync(run.First);

        // Assert
        Assert.Equal(ScimResumeState.Confirmed, progress.State);
        Assert.Equal((1, 0), (await run.AppliedAsync(run.First), await run.AppliedAsync(run.Second)));
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_SecondTarget_IssuesItsOwnReceipt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.FirstConfirmed);
        var first = await run.ReceiptOfAsync(run.First);

        // Act
        var progress = await run.AdvanceAsync(run.Second);

        // Assert
        Assert.NotNull(progress.Receipt);
        Assert.NotEqual(first.OperationId, progress.Receipt.OperationId);
    }

    [Theory]
    [DatabaseLines]
    public async Task AdvanceAsync_ReceiptOfTheFirstTargetAsProofOfTheSecond_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.SecondAdvanced);
        run.Area.SubstituteProof = await run.ReceiptOfAsync(run.First);

        // Act
        var error = await Record.ExceptionAsync(() => run.AdvanceAsync(run.Second));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_FreshContextAfterARefusedSubstitute_KeepsTheSecondTargetAwaitingTheProjection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.SubstituteRefused);
        run.Area.SubstituteProof = null;
        await using var verify = new Db(run.Options);

        // Act
        var progress = await CreateService(verify, run.Area)
            .ReadAsync(Scope, run.Intent.OperationId, TestCancellationToken);

        // Assert
        Assert.Equal(
            ScimResumeState.AwaitingProjection,
            progress.Single(item => item.Target == run.Second)
                .State);
    }

    [Theory]
    [DatabaseLines]
    public async Task HistoryAsync_FirstTarget_RecordsEveryStateWithTheReasonAndNoJournalEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var run = await AuthorityRun.StartAsync(Server, databaseLevel, efLevel);
        await run.ArrangeAsync(AuthorityStage.SubstituteRefused);
        run.Area.SubstituteProof = null;
        await using var verify = new Db(run.Options);

        // Act
        var changes = await CreateService(verify, run.Area)
            .HistoryAsync(Scope, run.Intent.OperationId, run.First, -1, 15, TestCancellationToken);

        // Assert
        Assert.Equal(
            [
                ScimResumeState.Accepted, ScimResumeState.Blocked, ScimResumeState.AwaitingProjection,
                ScimResumeState.Blocked, ScimResumeState.Confirmed,
            ],
            changes.Select(change => change.State));

        Assert.All(changes, change => Assert.Equal("operator-correction", change.ReasonCode));
        Assert.Empty(
            await verify
                .Set<ScimJournalEntry>()
                .ToArrayAsync(TestCancellationToken));
    }

    private enum AuthorityStage
    {
        Seeded,
        Previewed,
        Accepted,
        ReorderedAccepted,
        ConflictRefused,
        Forbidden,
        Unfenced,
        Fenced,
        Resumed,
        IncarnationBlocked,
        ForeignProofRefused,
        FirstConfirmed,
        SecondAdvanced,
        SubstituteRefused,
    }

    /// <summary>
    /// Two local account targets under one operator correction; the account area decides authority, fences,
    /// incarnation and the proof of each step, and the second half of the stages runs on a resumed context.
    /// </summary>
    private sealed class AuthorityRun : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly Db _first;
        private Db? _resumed;
        private AuthorityStage _stage = AuthorityStage.Seeded;

        private AuthorityRun(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            Options = HostBuilder<Db>(database, connection)
                .UseScimStore("Resume_")
                .Options;

            _first = new Db(Options);
            Intent = new ScimResumeIntent(Guid.NewGuid(), "operator-correction", [First, Second]);
        }

        internal DbContextOptions<Db> Options { get; }

        internal AccountArea Area { get; } = new();

        internal ScimResumeTarget First { get; } = ScimManagementRecoveryValues.CreateTarget("first");

        internal ScimResumeTarget Second { get; } = ScimManagementRecoveryValues.CreateTarget("second");

        internal ScimResumeIntent Intent { get; }

        internal Db Db => _resumed ?? _first;

        internal EfScimManagementRecovery<Db> Service => CreateService(Db, Area);

        public async ValueTask DisposeAsync()
        {
            if (_resumed is not null)
            {
                await _resumed.DisposeAsync();
            }

            await _first.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<AuthorityRun> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var run = new AuthorityRun(database, connection);
            await run._first.Database.EnsureCreatedAsync(TestCancellationToken);
            run._first.Targets.AddRange(new Local { Id = "first" }, new Local { Id = "second" });
            await run._first.SaveChangesAsync(TestCancellationToken);
            run._first.ChangeTracker.Clear();

            return run;
        }

        /// <summary>Moves the operation through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            AuthorityStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        internal Task<ScimResumeProgress> AdvanceAsync(
            ScimResumeTarget target
        ) => Service.AdvanceAsync(Scope, Intent.OperationId, target, TestCancellationToken);

        internal async Task<int> AppliedAsync(
            ScimResumeTarget target
        ) => (await Db
            .Targets
            .AsNoTracking()
            .SingleAsync(row => row.Id == target.ObjectKey, TestCancellationToken)).Applied;

        internal async Task<ScimResumeResult> ReceiptOfAsync(
            ScimResumeTarget target
        ) => (await Service.ReadAsync(Scope, Intent.OperationId, TestCancellationToken))
            .Single(item => item.Target == target)
            .Receipt
            ?? throw new InvalidOperationException("The target has no receipt.");

        // WHY: Every switch of the account area stays in force for the stages after it, and each advance builds on
        // the progress the stage before persisted, as with an operator who works through blockers one by one.
        private async Task EnterAsync(
            AuthorityStage stage
        )
        {
            switch (stage)
            {
                case AuthorityStage.Previewed:
                    Area.MutatePreview = true;
                    await Service.PreviewAsync(Scope, First, TestCancellationToken);
                    Area.MutatePreview = false;
                    break;
                case AuthorityStage.Accepted:
                    await Service.AcceptAsync(Scope, Intent, TestCancellationToken);
                    break;
                case AuthorityStage.ReorderedAccepted:
                    await Service.AcceptAsync(Scope, Intent with { Targets = [Second, First] }, TestCancellationToken);
                    break;
                case AuthorityStage.ConflictRefused:
                    _ = await Record.ExceptionAsync(() => Service.AcceptAsync(
                        Scope,
                        Intent with { ReasonCode = "changed" },
                        TestCancellationToken));

                    break;
                case AuthorityStage.Forbidden:
                    Area.Allowed = false;
                    _ = await Record.ExceptionAsync(() => AdvanceAsync(First));
                    break;
                case AuthorityStage.Unfenced:
                    (Area.Allowed, Area.Fenced) = (true, false);
                    await AdvanceAsync(First);
                    break;
                case AuthorityStage.Fenced:
                    Area.Fenced = true;
                    await AdvanceAsync(First);
                    break;
                case AuthorityStage.Resumed:
                    _resumed = new Db(Options);
                    break;
                case AuthorityStage.IncarnationBlocked:
                    Area.Incarnation = "replacement";
                    await AdvanceAsync(First);
                    break;
                case AuthorityStage.ForeignProofRefused:
                    (Area.Incarnation, Area.ForeignProof) = (First.Incarnation, true);
                    _ = await Record.ExceptionAsync(() => AdvanceAsync(First));
                    break;
                case AuthorityStage.FirstConfirmed:
                    Area.ForeignProof = false;
                    await AdvanceAsync(First);
                    break;
                case AuthorityStage.SecondAdvanced:
                    await AdvanceAsync(Second);
                    break;
                case AuthorityStage.SubstituteRefused:
                    Area.SubstituteProof = await ReceiptOfAsync(First);
                    _ = await Record.ExceptionAsync(() => AdvanceAsync(Second));
                    break;
                case AuthorityStage.Seeded:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }
}
