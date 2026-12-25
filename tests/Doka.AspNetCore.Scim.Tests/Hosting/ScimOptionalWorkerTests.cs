using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Async;
using Microsoft.Extensions.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimOptionalWorkerTests
{
    private const int IdleEvent = 4020;

    private static readonly Type[] s_stores =
    [
        typeof(IScimAsyncStore), typeof(IScimSetStore), typeof(IScimSetProcessingStore),
        typeof(IScimSetTerminationStore),
    ];

    public static TheoryData<string> Workers => new(
        "ScimAsyncWorker",
        "ScimPushWorker",
        "ScimPublicationRecoveryWorker",
        "ScimSetRetention");

    public static TheoryData<string, string> LoggingWorkers => new()
    {
        { "ScimAsyncWorker", "asyncResults" },
        { "ScimPushWorker", "setPush" },
        { "ScimPublicationRecoveryWorker", "setRecovery" },
    };

    public static TheoryData<string, Type[], Type> ActiveWorkers => new()
    {
        { "ScimAsyncWorker", [typeof(IScimAsyncAuthority)], typeof(IScimAsyncStore) },
        {
            "ScimPushWorker", [typeof(IScimSetFeedAuthority), typeof(IScimPushFeedDirectory)],
            typeof(IScimPushFeedDirectory)
        },
        {
            "ScimPublicationRecoveryWorker",
            [typeof(IScimSetFeedAuthority), typeof(IScimPublicationCorrectionAuthority)],
            typeof(IScimPublicationCorrectionAuthority)
        },
        { "ScimSetRetention", [typeof(IScimPublicationSubscriptions)], typeof(IScimSetProcessingStore) },
    };

    public static TheoryData<string> SwitchedOffEventWorkers => new("ScimPushWorker", "ScimPublicationRecoveryWorker");

    [Theory]
    [MemberData(nameof(Workers))]
    public async Task StartAsync_PrerequisiteNotRegistered_EndsWithoutResolvingAStore(
        string worker
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resolutions = new Resolutions();
        var log = new ScimTestLog();
        using var host = Build(resolutions, [], null, log);
        var service = Worker(host, worker);

        // Act
        await service.StartAsync(cancellationToken);
        await EndOrFailureAsync(service, log, cancellationToken);

        // Assert
        Assert.True(
            Assert.IsType<Task>(service.ExecuteTask, exactMatch: false)
                .IsCompletedSuccessfully);

        Assert.DoesNotContain(log.Entries, entry => entry.Level >= LogLevel.Error);
        Assert.Empty(resolutions.Resolved);
    }

    [Theory]
    [MemberData(nameof(LoggingWorkers))]
    public async Task StartAsync_PrerequisiteNotRegistered_LogsTheReasonAndTheRemedy(
        string worker,
        string feature
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        using var host = Build(new Resolutions(), [], null, log);
        var service = Worker(host, worker);

        // Act
        await service.StartAsync(cancellationToken);
        await EndOrFailureAsync(service, log, cancellationToken);

        // Assert
        var entry = Assert.Single(log.Entries, entry => entry.EventId == IdleEvent);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.StartsWith($"The {feature} worker stays idle.", entry.Message, StringComparison.Ordinal);
        Assert.Contains("Register an I", entry.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(ActiveWorkers))]
    public async Task StartAsync_PrerequisitesRegistered_RunsItsPasses(
        string worker,
        Type[] contracts,
        Type first
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resolutions = new Resolutions();
        using var host = Build(resolutions, contracts, null, new ScimTestLog());
        var service = Worker(host, worker);

        // Act
        await service.StartAsync(cancellationToken);
        await resolutions.WaitForAsync(first, cancellationToken);
        await service.StopAsync(cancellationToken);

        // Assert
        Assert.Contains(first, resolutions.Resolved);
    }

    [Theory]
    [MemberData(nameof(SwitchedOffEventWorkers))]
    public async Task StartAsync_SecurityEventsSwitchedOff_EndsWithoutResolvingAContract(
        string worker
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resolutions = new Resolutions();
        var log = new ScimTestLog();
        using var host = Build(
            resolutions,
            [
                typeof(IScimSetFeedAuthority), typeof(IScimPushFeedDirectory),
                typeof(IScimPublicationCorrectionAuthority),
            ],
            new ScimSetTransportOptions { Enabled = false },
            log);

        var service = Worker(host, worker);

        // Act
        await service.StartAsync(cancellationToken);
        await EndOrFailureAsync(service, log, cancellationToken);

        // Assert
        Assert.True(
            Assert.IsType<Task>(service.ExecuteTask, exactMatch: false)
                .IsCompletedSuccessfully);

        Assert.Empty(resolutions.Resolved);
    }

    [Fact]
    public async Task StartAsync_SecurityEventsSwitchedOff_KeepsRemovingStoredTokens()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var resolutions = new Resolutions();
        using var host = Build(
            resolutions,
            [typeof(IScimPublicationSubscriptions)],
            new ScimSetTransportOptions { Enabled = false },
            new ScimTestLog());

        var service = Worker(host, "ScimSetRetention");

        // Act
        await service.StartAsync(cancellationToken);
        await resolutions.WaitForAsync(typeof(IScimSetProcessingStore), cancellationToken);
        await service.StopAsync(cancellationToken);

        // Assert
        Assert.Contains(typeof(IScimSetProcessingStore), resolutions.Resolved);
    }

    [Fact]
    public void Workers_InvalidAsyncOptionsWithoutAnyContract_FailToStart()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddScimProvider();
        builder.Services.AddSingleton(new ScimAsyncOptions { ResultLifetime = TimeSpan.Zero });
        using var host = builder.Build();

        // Act
        // WHY: Record.Exception runs the callback before it returns, while the captured value is not disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => host
            .Services
            .GetServices<IHostedService>()
            .ToArray());

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(nameof(ScimAsyncOptions.ResultLifetime), failure.ParamName);
    }

    [Fact]
    public void Workers_ValidAsyncOptionsWithoutAnyContract_Start()
    {
        // Arrange
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddScimProvider();
        builder.Services.AddSingleton(new ScimAsyncOptions { ResultLifetime = TimeSpan.FromHours(1) });
        using var host = builder.Build();

        // Act
        var workers = host
            .Services
            .GetServices<IHostedService>()
            .ToArray();

        // Assert
        Assert.Contains(
            workers,
            worker => worker.GetType()
                    .Name
                == "ScimAsyncWorker");
    }

    // WHY: A worker that does not stay idle runs its first pass at once and logs the failing store as an error,
    // so the test ends on that error instead of waiting for a worker that never finishes.
    private static async Task EndOrFailureAsync(
        BackgroundService service,
        ScimTestLog log,
        CancellationToken cancellationToken
    ) => await Task.WhenAny(
        Assert.IsType<Task>(service.ExecuteTask, exactMatch: false),
        log.WaitForAsync(entry => entry.Level >= LogLevel.Error, cancellationToken));

    private static IHost Build(
        Resolutions resolutions,
        Type[] contracts,
        ScimSetTransportOptions? events,
        ScimTestLog log
    )
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(log);
        builder.Services.AddSingleton<TimeProvider>(new FirstTickNow());
        builder.Services.AddScimProvider();
        if (events is not null)
        {
            builder.Services.AddSingleton(events);
        }

        foreach (var service in s_stores
            .Concat(contracts)
            .ToArray())
        {
            builder.Services.AddScoped(service, _ => resolutions.Record(service));
        }

        return builder.Build();
    }

    private static BackgroundService Worker(
        IHost host,
        string name
    ) => host
        .Services
        .GetServices<IHostedService>()
        .OfType<BackgroundService>()
        .Single(service => service.GetType()
                .Name
            == name);

    /// <summary>Records which store or host contract a worker asked for; every resolution then fails.</summary>
    private sealed class Resolutions
    {
        private readonly ConcurrentQueue<Type> _resolved = new();
        private readonly ConcurrentDictionary<Type, TaskCompletionSource> _signals = new();

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        internal Type[] Resolved => _resolved.ToArray();

        internal object Record(
            Type service
        )
        {
            _resolved.Enqueue(service);
            Signal(service)
                .TrySetResult();

            throw new InvalidOperationException("The store is unavailable to the worker under test.");
        }

        internal Task WaitForAsync(
            Type service,
            CancellationToken cancellationToken
        ) => Signal(service)
            .Task
            .WaitAsync(cancellationToken);

        private TaskCompletionSource Signal(
            Type service
        ) => _signals.GetOrAdd(
            service,
            _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    /// <summary>A system clock whose periodic timers tick at once, so a worker's first pass starts directly.</summary>
    private sealed class FirstTickNow : TimeProvider
    {
        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        ) => base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
