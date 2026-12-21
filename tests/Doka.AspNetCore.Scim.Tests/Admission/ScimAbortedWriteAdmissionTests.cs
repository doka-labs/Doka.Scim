using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed class ScimAbortedWriteAdmissionTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";

    private const string CreateUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"created"}""";

    [Fact]
    public async Task Create_ClientAbortsWhileTheCommitIsPending_HoldsThePermitUntilTheCommitCompleted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(WriteStage.Committing, cancellationToken);

        // Act
        var observed = await fixture.AbortDuringTheWriteAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(observed.AbortedSend, exactMatch: false);
        Assert.Equal(1, observed.HeldAfterTheAbort);
        Assert.False(observed.SpareAfterTheAbort);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, observed.OtherStatus);
        AssertOccupied(observed.OtherText);
        Assert.Equal(["committed while 1 held"], observed.Endings);
        Assert.Equal(0, observed.HeldAfterTheWrite);
        Assert.True(observed.SpareAfterTheWrite);
        Assert.Equal(1, observed.Entries);
        Assert.Equal(1, observed.Users);
        Assert.Equal(1, observed.JournalEntries);
    }

    [Fact]
    public async Task Create_ClientAbortsBeforeTheChangesAreSaved_HoldsThePermitUntilTheRollbackCompleted()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(WriteStage.Saving, cancellationToken);

        // Act
        var observed = await fixture.AbortDuringTheWriteAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(observed.AbortedSend, exactMatch: false);
        Assert.Equal(1, observed.HeldAfterTheAbort);
        Assert.False(observed.SpareAfterTheAbort);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, observed.OtherStatus);
        AssertOccupied(observed.OtherText);
        Assert.Equal(["rolled back while 1 held"], observed.Endings);
        Assert.Equal(0, observed.HeldAfterTheWrite);
        Assert.True(observed.SpareAfterTheWrite);
        Assert.Equal(1, observed.Entries);
        Assert.Equal(0, observed.Users);
        Assert.Equal(0, observed.JournalEntries);
    }

    private static void AssertOccupied(
        string text
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            Occupied,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    private enum WriteStage
    {
        Saving,
        Committing,
    }

    private sealed record Observation(
        Exception? AbortedSend,
        int HeldAfterTheAbort,
        bool SpareAfterTheAbort,
        HttpStatusCode OtherStatus,
        string OtherText,
        string[] Endings,
        int HeldAfterTheWrite,
        bool SpareAfterTheWrite,
        int Entries,
        int Users,
        int JournalEntries
    );

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly TaskCompletionSource _aborted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ScimAdmissionProbe _probe = new(new ScimAdmissionOptions { Capacity = 1 });
        private readonly WriteGate _write;
        private ScimProviderTestHost? _host;

        private Fixture(
            WriteStage stage
        )
        {
            _write = new WriteGate(_probe, stage);
        }

        public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;

        internal static async Task<Fixture> StartAsync(
            WriteStage stage,
            CancellationToken cancellationToken
        )
        {
            var fixture = new Fixture(stage);
            fixture._host = await ScimProviderTestHost.StartAsync(
                new ScimProviderTestPolicy
                {
                    Interceptors = [fixture._write],
                    ConfigureServices = services => services
                        .AddSingleton<IScimAdmissionCoordinator>(fixture._probe)
                        .AddSingleton<IStartupFilter>(new AbortSignal(fixture._aborted)),
                },
                cancellationToken);

            return fixture;
        }

        /// <summary>Closes the client connection while the write is held; reports the budget around its end.</summary>
        internal async Task<Observation> AbortDuringTheWriteAsync(
            CancellationToken cancellationToken
        )
        {
            var host = Assert.IsType<ScimProviderTestHost>(_host, exactMatch: false);
            _write.Arm();
            _probe.Reset();
            using var client = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var sending = host.SendAsync(HttpMethod.Post, "/Users", client.Token, CreateUser);
            await ScimAdmissionProbe.ReachedAsync(_write.Reached.WaitAsync(cancellationToken), sending);
            await client.CancelAsync();
            var abortedSend = await Record.ExceptionAsync(() => sending);
            await _aborted.Task.WaitAsync(cancellationToken);
            var entries = _probe.Entries;
            var heldAfterTheAbort = _probe.Held;
            await using var spareAfterTheAbort = await _probe.Budget.TryEnterAsync(
                ScimAdmissionUse.Request,
                cancellationToken);

            using var other = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, CreateUser);
            var otherText = await other.Content.ReadAsStringAsync(cancellationToken);
            _write.Proceed.SetResult();
            await _probe.ReleasedAsync(cancellationToken);
            var heldAfterTheWrite = _probe.Held;
            await using var spareAfterTheWrite = await _probe.Budget.TryEnterAsync(
                ScimAdmissionUse.Request,
                cancellationToken);

            return new Observation(
                abortedSend,
                heldAfterTheAbort,
                spareAfterTheAbort is not null,
                other.StatusCode,
                otherText,

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                _write.Endings.ToArray(),
                heldAfterTheWrite,
                spareAfterTheWrite is not null,
                entries,
                await host.CountAsync<ScimUser>(cancellationToken),
                await host.CountAsync<ScimJournalEntry>(cancellationToken));
        }
    }

    /// <summary>Completes once the server saw the connection of the armed request close.</summary>
    private sealed class AbortSignal : IStartupFilter
    {
        private readonly TaskCompletionSource _aborted;

        internal AbortSignal(
            TaskCompletionSource aborted
        )
        {
            _aborted = aborted;
        }

        public Action<IApplicationBuilder> Configure(
            Action<IApplicationBuilder> next
        ) => app =>
        {
            app.Use((http, following) =>
            {
                http.RequestAborted.Register(() => _aborted.TrySetResult());
                return following(http);
            });

            next(app);
        };
    }

    /// <summary>Holds the armed write at one stage; records how its transaction ended and what was held then.</summary>
    private sealed class WriteGate : DbTransactionInterceptor, ISaveChangesInterceptor
    {
        private readonly ScimAdmissionProbe _probe;
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly WriteStage _stage;
        private int _armed;
        private int _recording;

        internal WriteGate(
            ScimAdmissionProbe probe,
            WriteStage stage
        )
        {
            _probe = probe;
            _stage = stage;
        }

        internal Task Reached => _reached.Task;

        internal TaskCompletionSource Proceed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal ConcurrentQueue<string> Endings { get; } = new();

        public async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            await HoldAsync(WriteStage.Saving);
            return result;
        }

        internal void Arm()
        {
            Volatile.Write(ref _recording, 1);
            Volatile.Write(ref _armed, 1);
        }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            await HoldAsync(WriteStage.Committing);
            return result;
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            Record("committed");
            return Task.CompletedTask;
        }

        public override void TransactionCommitted(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) => Record("committed");

        public override Task TransactionRolledBackAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            Record("rolled back");
            return Task.CompletedTask;
        }

        public override void TransactionRolledBack(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) => Record("rolled back");

        // WHY: The gate does not observe the token of the write, so that only the test decides when the write goes on.
        private async ValueTask HoldAsync(
            WriteStage stage
        )
        {
            if (stage == _stage
                && Interlocked.Exchange(ref _armed, 0) == 1)
            {
                _reached.SetResult();
                await Proceed.Task;
            }
        }

        private void Record(
            string ending
        )
        {
            if (Volatile.Read(ref _recording) == 1)
            {
                Endings.Enqueue($"{ending} while {_probe.Held} held");
            }
        }
    }
}
