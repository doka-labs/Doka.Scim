namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Collects what a test host logs, so that a test can read the entries meant for the operator.</summary>
internal sealed class ScimTestLog : ILoggerProvider
{
    private readonly ConcurrentQueue<Entry> _entries = new();
    private readonly Lock _gate = new();
    private TaskCompletionSource _logged = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal IReadOnlyCollection<Entry> Entries => _entries;

    public ILogger CreateLogger(
        string categoryName
    ) => new CategoryLogger(categoryName, this);

    public void Dispose() { }

    /// <summary>Completes once an entry with the event ID has been logged.</summary>
    internal Task WaitForAsync(
        int eventId,
        CancellationToken cancellationToken
    ) => WaitForAsync(entry => entry.EventId == eventId, cancellationToken);

    /// <summary>Completes once an entry the predicate accepts has been logged.</summary>
    internal async Task WaitForAsync(
        Func<Entry, bool> accepts,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            Task logged;
            lock (_gate)
            {
                logged = _logged.Task;
            }

            if (_entries.Any(accepts))
            {
                return;
            }

            await logged.WaitAsync(cancellationToken);
        }
    }

    private void Add(
        Entry entry
    )
    {
        _entries.Enqueue(entry);
        TaskCompletionSource logged;
        lock (_gate)
        {
            logged = _logged;
            _logged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        logged.TrySetResult();
    }

    internal sealed record Entry(
        string Category,
        LogLevel Level,
        int EventId,
        string Message
    )
    {
        /// <summary>Gets the values of the structured state and the text of the attached exception.</summary>
        internal string Details { get; init; } = string.Empty;
    }

    private sealed class CategoryLogger : ILogger
    {
        private readonly ScimTestLog _log;
        private readonly string _name;

        internal CategoryLogger(
            string name,
            ScimTestLog log
        )
        {
            _name = name;
            _log = log;
        }

        public IDisposable? BeginScope<TState>(
            TState state
        )
            where TState : notnull => null;

        public bool IsEnabled(
            LogLevel logLevel
        ) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => _log.Add(
            new Entry(_name, logLevel, eventId.Id, formatter(state, exception))
            {
                Details = string.Join(' ', state as IEnumerable<KeyValuePair<string, object?>> ?? []) + exception,
            });
    }
}
