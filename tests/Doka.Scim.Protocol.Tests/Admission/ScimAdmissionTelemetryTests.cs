namespace Doka.Scim.Protocol.Tests.Admission;

public sealed class ScimAdmissionTelemetryTests
{
    private const string Wait = "doka.scim.admission.wait.duration";
    private const string Active = "doka.scim.admission.active.duration";
    private const string Unreturned = "doka.scim.admission.unreturned";

    [Fact]
    public async Task EnterAsync_CapacityFree_RecordsAGrantedEntry()
    {
        // Arrange
        using var capture = new Capture();
        var admission = Budget(new ScimAdmissionOptions { Capacity = 1 });

        // Act
        await using var permit = await EnterAsync(
            admission,
            ScimAdmissionUse.Worker,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([(Wait, "worker", "granted")], capture.Measurements);
    }

    [Fact]
    public async Task DisposeAsync_PermitReturnedTwice_RecordsItsActiveTimeOnce()
    {
        // Arrange
        var admission = Budget(new ScimAdmissionOptions { Capacity = 1 });
        using var capture = new Capture();
        var permit = await EnterAsync(
            admission,
            ScimAdmissionUse.SerialReservation,
            TestContext.Current.CancellationToken);

        // Act
        await permit.DisposeAsync();
        await permit.DisposeAsync();

        // Assert
        Assert.Equal(
            [(Wait, "serial_reservation", "granted"), (Active, "serial_reservation", null)],
            capture.Measurements);
    }

    [Fact]
    public async Task EnterAsync_CapacityOccupiedWithoutAQueue_RecordsAnOccupiedEntry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = Budget(new ScimAdmissionOptions { Capacity = 1 });
        await using var held = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        using var capture = new Capture();

        // Act
        var error = await Record.ExceptionAsync(() => EnterAsync(
            admission,
            ScimAdmissionUse.Request,
            cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.Equal([(Wait, "request", "occupied")], capture.Measurements);
    }

    [Fact]
    public async Task TryEnterAsync_CapacityOccupied_RecordsAnOccupiedEntry()
    {
        // Arrange
        var admission = Budget(new ScimAdmissionOptions { Capacity = 1 });
        await using var held = admission.TryEnter(ScimAdmissionUse.Request);
        using var capture = new Capture();

        // Act
        var permit = await ScimAdmissionGuard.TryEnterAsync(
            Services.Instance,
            admission,
            ScimAdmissionUse.Request,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(permit);
        Assert.Equal([(Wait, "request", "occupied")], capture.Measurements);
    }

    [Fact]
    public async Task EnterAsync_QueueFull_RecordsAFullQueue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = Queue(TimeSpan.FromMinutes(1));
        var held = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var queued = admission
            .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
            .AsTask();

        using var capture = new Capture();

        // Act
        var error = await Record.ExceptionAsync(() => EnterAsync(
            admission,
            ScimAdmissionUse.Request,
            cancellationToken));

        held?.Dispose();
        await using var served = await queued;

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.Equal([(Wait, "request", "queue_full")], capture.Measurements);
    }

    [Fact]
    public async Task EnterAsync_WaitEnds_RecordsAnExpiredEntry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var admission = Queue(TimeSpan.FromMilliseconds(1));
        await using var held = await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        using var capture = new Capture();

        // Act
        var error = await Record.ExceptionAsync(() => EnterAsync(
            admission,
            ScimAdmissionUse.Request,
            cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.Equal([(Wait, "request", "expired")], capture.Measurements);
    }

    [Fact]
    public async Task EnterAsync_CallerCancelsTheWait_RecordsACancelledEntry()
    {
        // Arrange
        var admission = Queue(TimeSpan.FromMinutes(1));
        await using var held = admission.TryEnter(ScimAdmissionUse.Request);
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var capture = new Capture();
        var entering = EnterAsync(admission, ScimAdmissionUse.Request, abort.Token);

        // Act
        await abort.CancelAsync();
        var error = await Record.ExceptionAsync(() => entering);

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal([(Wait, "request", "cancelled")], capture.Measurements);
    }

    [Fact]
    public async Task EnterAsync_CoordinatorFails_RecordsAFailedEntry()
    {
        // Arrange
        var coordinator = new Coordinator { EntryFailure = new InvalidOperationException("Unreachable.") };
        using var capture = new Capture();

        // Act
        var error = await Record.ExceptionAsync(() => EnterAsync(
            coordinator,
            ScimAdmissionUse.Request,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.Equal([(Wait, "request", "failed")], capture.Measurements);
    }

    [Fact]
    public async Task EnterAsync_HostCoordinatorRefusesWithItsOwnError_RecordsARefusedEntry()
    {
        // Arrange
        var coordinator = new Coordinator { EntryFailure = new ScimProtocolException(503, null, "Busy.") };
        using var capture = new Capture();

        // Act
        var error = await Record.ExceptionAsync(() => EnterAsync(
            coordinator,
            ScimAdmissionUse.Request,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.Equal([(Wait, "request", "refused")], capture.Measurements);
    }

    [Fact]
    public async Task DisposeAsync_CoordinatorDoesNotRecordTheReturn_CountsTheUnreturnedPermit()
    {
        // Arrange
        var permit = await EnterAsync(
            new Coordinator(),
            ScimAdmissionUse.Request,
            TestContext.Current.CancellationToken);

        using var capture = new Capture();

        // Act
        await permit.DisposeAsync();

        // Assert
        Assert.Equal([(Active, "request", null), (Unreturned, "request", null)], capture.Measurements);
    }

    private static ScimLocalAdmission Budget(
        ScimAdmissionOptions options
    ) => new(options, TimeProvider.System);

    private static ScimLocalAdmission Queue(
        TimeSpan maximumWait
    ) => Budget(
        new ScimAdmissionOptions
        {
            Capacity = 1,
            AllowWaiting = true,
            MaximumWait = maximumWait,
        });

    private static Task<IScimAdmissionLease> EnterAsync(
        IScimAdmissionCoordinator coordinator,
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    ) => ScimAdmissionGuard
        .EnterAsync(Services.Instance, coordinator, use, cancellationToken)
        .AsTask();

    /// <summary>
    /// Collects the admission measurements recorded in the flow that created it, so parallel cases do not leak in.
    /// </summary>
    private sealed class Capture : IDisposable
    {
        private static readonly AsyncLocal<Capture?> s_current = new();
        private readonly MeterListener _listener;
        private readonly ConcurrentQueue<(string Instrument, string? Use, string? Outcome)> _measurements = new();

        internal Capture()
        {
            _listener = new MeterListener
            {
                InstrumentPublished = (instrument, listener) =>
                {
                    if (instrument.Meter.Name == "Doka.Scim.Protocol")
                    {
                        listener.EnableMeasurementEvents(instrument);
                    }
                },
            };

            _listener.SetMeasurementEventCallback<double>((instrument, _, tags, _) => Keep(instrument, tags));
            _listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) => Keep(instrument, tags));
            _listener.Start();
            s_current.Value = this;
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        internal (string Instrument, string? Use, string? Outcome)[] Measurements => _measurements.ToArray();

        public void Dispose()
        {
            s_current.Value = null;
            _listener.Dispose();
        }

        // WHY: Every running capture receives each measurement, so only the one of the recording flow keeps it.
        private void Keep(
            Instrument instrument,
            ReadOnlySpan<KeyValuePair<string, object?>> tags
        )
        {
            if (s_current.Value != this)
            {
                return;
            }

            _measurements.Enqueue(
                (instrument.Name, Tag(tags, "scim.admission.use"), Tag(tags, "scim.admission.outcome")));
        }

        private static string? Tag(
            ReadOnlySpan<KeyValuePair<string, object?>> tags,
            string name
        )
        {
            foreach (var (key, value) in tags)
            {
                if (key == name)
                {
                    return value as string;
                }
            }

            return null;
        }
    }

    /// <summary>A host's coordinator that fails entries on demand and never records a return.</summary>
    private sealed class Coordinator : IScimAdmissionCoordinator
    {
        internal Exception? EntryFailure { get; init; }

        public ValueTask<IScimAdmissionLease> EnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => EntryFailure is { } failure
            ? ValueTask.FromException<IScimAdmissionLease>(failure)
            : ValueTask.FromResult<IScimAdmissionLease>(new Lease());

        public ValueTask<IScimAdmissionLease?> TryEnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        private sealed class Lease : IScimAdmissionLease
        {
            public void Dispose() => throw new InvalidOperationException("Unreachable.");

            public ValueTask DisposeAsync() => throw new InvalidOperationException("Unreachable.");
        }
    }

    private sealed class Services : IServiceProvider
    {
        internal static readonly Services Instance = new();

        public object? GetService(
            Type serviceType
        ) => serviceType == typeof(ILoggerFactory)
            ? NullLoggerFactory.Instance
            : null;
    }
}
