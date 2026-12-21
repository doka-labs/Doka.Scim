using Doka.AspNetCore.Scim.Journal;
using Microsoft.Extensions.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Journal;

public sealed class ScimJournalWorkerTests
{
    [Fact]
    public async Task StopAsync_PassFailingWhileTheHostStops_EndsTheWorkerWithoutAnError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var maintenance = new FailingOnStop();
        var errors = new ErrorRecorder();
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(errors);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<IScimJournalMaintenance>(_ => maintenance);
        builder.Services.AddScimJournalMaintenance();
        using var host = builder.Build();
        await host.StartAsync(cancellationToken);
        await maintenance.Entered.Task.WaitAsync(cancellationToken);

        // Act
        await host.StopAsync(cancellationToken);

        // Assert
        Assert.True(maintenance.Failed);
        Assert.Empty(errors.Entries);
    }

    /// <summary>A store whose pass waits until the host stops and then fails, as an unreachable store does.</summary>
    private sealed class FailingOnStop : IScimJournalMaintenance
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal bool Failed { get; private set; }

        public async Task<int> PurgeDueAsync(
            int maximumEntries,
            CancellationToken cancellationToken
        )
        {
            Entered.TrySetResult();
            await Task
                .Delay(Timeout.InfiniteTimeSpan, cancellationToken)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            Failed = true;

            throw new InvalidOperationException("The store closed while the host stopped.");
        }
    }

    /// <summary>Records every log entry of level Error or above with its category.</summary>
    private sealed class ErrorRecorder : ILoggerProvider
    {
        internal ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(
            string categoryName
        ) => new Recorder(categoryName, Entries);

        public void Dispose() { }

        private sealed class Recorder : ILogger
        {
            private readonly string _category;
            private readonly ConcurrentQueue<string> _entries;

            public Recorder(
                string category,
                ConcurrentQueue<string> entries
            )
            {
                _category = category;
                _entries = entries;
            }

            public IDisposable? BeginScope<TState>(
                TState state
            )
                where TState : notnull => null;

            public bool IsEnabled(
                LogLevel logLevel
            ) => logLevel >= LogLevel.Error;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (IsEnabled(logLevel))
                {
                    _entries.Enqueue(_category + ": " + formatter(state, exception));
                }
            }
        }
    }
}
