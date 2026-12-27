using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncRetentionSpecification<TServer>
{
    private static ScimAsyncOptions Lifetimes => ScimAsyncRetentionValues.Lifetimes;

    [Theory]
    [DatabaseLines]
    public async Task GetRetentionAsync_ResultPastItsLifetime_ReportsItUntilThePurge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CompletedLab.StartAsync(database, 1, cancellationToken);
        lab.Clock.Advance(TimeSpan.FromDays(8));

        // Act
        var before = await lab.Store.GetRetentionAsync(Lifetimes, cancellationToken);
        await lab.PurgeResultsAsync(Lifetimes);
        var after = await lab.Store.GetRetentionAsync(Lifetimes, cancellationToken);

        // Assert
        Assert.Equal(
            new ScimAsyncRetentionStatus(0, null, 1, lab.Completed + Lifetimes.ResultLifetime, 0, null),
            before);

        Assert.Equal(new ScimAsyncRetentionStatus(0, null, 0, null, 0, null), after);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetRetentionAsync_EvidencePastItsLifetime_ReportsItUntilThePurge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CompletedLab.StartAsync(database, 1, cancellationToken);
        lab.Clock.Advance(TimeSpan.FromDays(90));
        await lab.PurgeResultsAsync(Lifetimes);

        // Act
        var before = await lab.Store.GetRetentionAsync(Lifetimes, cancellationToken);
        await lab.PurgeEvidenceAsync(Lifetimes);
        var after = await lab.Store.GetRetentionAsync(Lifetimes, cancellationToken);

        // Assert
        Assert.Equal(
            new ScimAsyncRetentionStatus(0, null, 0, null, 1, lab.Completed + Lifetimes.HistoryLifetime),
            before);

        Assert.Equal(new ScimAsyncRetentionStatus(0, null, 0, null, 0, null), after);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetRetentionAsync_ExpiredSensitiveInput_ReportsItUntilThePurge(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await RetentionLab.StartAsync(database, cancellationToken);

        // Act
        var before = await lab.Store.GetRetentionAsync(Lifetimes, cancellationToken);
        await lab.Store.PurgeSensitiveAsync(10, cancellationToken);
        var after = await lab.Store.GetRetentionAsync(Lifetimes, cancellationToken);

        // Assert
        Assert.Equal((1, lab.Intents[Expired].SensitiveBodyExpires), (before.Inputs, before.OldestInputDue));
        Assert.Equal((0, null), (after.Inputs, after.OldestInputDue));
    }

    // WHY: The due time follows from the stored completion and the current lifetime, so a changed lifetime applies to
    // the results that are already stored.
    [Theory]
    [DatabaseLines(1, 1)]
    [DatabaseLines(5, 0)]
    public async Task PurgeAsync_ResultLifetimeChangedAfterTheCompletion_AppliesTheCurrentLifetime(
        int databaseLevel,
        int efLevel,
        int lifetimeDays,
        int purged
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CompletedLab.StartAsync(database, 1, cancellationToken);
        lab.Clock.Advance(TimeSpan.FromDays(3));

        // Act
        var count = await lab.PurgeResultsAsync(
            new ScimAsyncOptions { ResultLifetime = TimeSpan.FromDays(lifetimeDays) });

        // Assert
        Assert.Equal(purged, count);
    }

    [Theory]
    [DatabaseLines(1, false)]
    [DatabaseLines(5, true)]
    public async Task PurgeEvidenceAsync_HistoryLifetimeChangedAfterTheCompletion_AppliesTheCurrentLifetime(
        int databaseLevel,
        int efLevel,
        int lifetimeDays,
        bool readable
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CompletedLab.StartAsync(database, 1, cancellationToken);
        lab.Clock.Advance(TimeSpan.FromDays(3));

        // Act
        await lab.PurgeEvidenceAsync(new ScimAsyncOptions { HistoryLifetime = TimeSpan.FromDays(lifetimeDays) });

        // Assert
        var evidence = await lab.Store.EvidenceAsync(
            CompletedLab.Id(0),
            ScimAsyncRetentionValues.Scope,
            DateTimeOffset.MinValue,
            cancellationToken);

        Assert.Equal(readable, evidence is not null);
    }

    [Theory]
    [DatabaseLines]
    public async Task PurgeAsync_ParallelPurgers_RemoveEveryResultAndKeepTheEvidence(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await CompletedLab.StartAsync(database, 8, cancellationToken);
        lab.Clock.Advance(TimeSpan.FromDays(8));

        // Act
        await Task.WhenAll(lab.PurgeSeparatelyAsync(Lifetimes), lab.PurgeSeparatelyAsync(Lifetimes));

        // Assert
        var status = await lab.Store.GetRetentionAsync(Lifetimes, cancellationToken);
        var evidence = await lab.Store.EvidenceAsync(
            CompletedLab.Id(7),
            ScimAsyncRetentionValues.Scope,
            DateTimeOffset.MinValue,
            cancellationToken);

        Assert.Equal(0, status.Results);
        Assert.Equal(ScimHttpStatusCodes.BadRequest, evidence?.Status);
    }

    [Theory]
    [DatabaseLines("UPDATE")]
    [DatabaseLines("DELETE")]
    public async Task PurgeEvidenceAsync_LostLockConflictOnce_RunsTheStatementAgain(
        int databaseLevel,
        int efLevel,
        string statement
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var conflict = new ScimFirstCommandFailure(
            command => ScimDecisionGate.IsStatement(command, statement, "ScimAsyncOperations"),
            () => new ScimSerializationConflict()) { Armed = false };

        await using var lab = await CompletedLab.StartAsync(database, 1, cancellationToken, conflict);
        lab.Clock.Advance(TimeSpan.FromDays(90));
        await lab.PurgeResultsAsync(Lifetimes);
        conflict.Armed = true;
        using var telemetry = new ScimTelemetryCapture();

        // Act
        var redacted = await lab.PurgeEvidenceAsync(Lifetimes);

        // Assert
        Assert.Equal((1, 2), (redacted, conflict.Matches));
        Assert.Equal(1, telemetry.Count("doka.scim.store.repeats", "cleanup"));
    }

    /// <summary>Operations that ended at the same time, over a clock the test moves.</summary>
    private sealed class CompletedLab : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly ScimAdapterHost _host;
        private readonly AsyncServiceScope _scope;

        private CompletedLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            _scope = host.CreateScope();
            Completed = Clock.GetUtcNow();
            Store = Open(_scope.ServiceProvider);
        }

        internal ScimSteppedClock Clock { get; } = new();

        internal DateTimeOffset Completed { get; }

        internal EfScimAsyncStore<ScimAdapterContext> Store { get; }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<CompletedLab> StartAsync(
            ScimTestDatabase database,
            int operations,
            CancellationToken cancellationToken,
            params IInterceptor[] interceptors
        )
        {
            var lab = new CompletedLab(
                await ScimAdapterHost.StartAsync(
                    database,
                    _ => { },
                    options => options.AddInterceptors(interceptors),
                    cancellationToken),
                cancellationToken);

            for (var index = 0; index < operations; index++)
            {
                var intent = ScimAsyncRetentionValues.Missing with
                {
                    TransactionId = Id(index),
                    ProtectedSensitiveBody = null,
                };

                await lab.Store.AcceptAsync(intent, cancellationToken);
                await lab.Store.FailAsync(
                    ScimAsyncStates.Accepted(intent),
                    new ScimAsyncTerminal([1], ScimHttpStatusCodes.BadRequest, null, null)
                    {
                        CollectionKey = intent.CollectionKey,
                    },
                    [],
                    cancellationToken);
            }

            return lab;
        }

        internal static string Id(
            int index
        ) => "6c0e1c7e4b2a4f0f9a3b5d7e8f90123" + index;

        internal Task<int> PurgeResultsAsync(
            ScimAsyncOptions options
        ) => Store.PurgeAsync(Clock.GetUtcNow() - options.ResultLifetime, 32, _cancellationToken);

        internal Task<int> PurgeEvidenceAsync(
            ScimAsyncOptions options
        ) => Store.PurgeEvidenceAsync(Clock.GetUtcNow() - options.HistoryLifetime, 32, _cancellationToken);

        /// <summary>Purges results in batches of three on a context of its own.</summary>
        internal async Task PurgeSeparatelyAsync(
            ScimAsyncOptions options
        )
        {
            await using var scope = _host.CreateScope();
            var store = Open(scope.ServiceProvider);
            while (await store.PurgeAsync(Clock.GetUtcNow() - options.ResultLifetime, 3, _cancellationToken) != 0)
            {
                // WHY: Each call removes the next batch and reports whether another one may follow.
            }
        }

        private EfScimAsyncStore<ScimAdapterContext> Open(
            IServiceProvider services
        ) => new(
            services.GetRequiredService<ScimAdapterContext>(),
            services.GetRequiredService<EfScimStore<ScimAdapterContext>>(),
            Clock);
    }
}
