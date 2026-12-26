using System.Diagnostics;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>
///     Collects every log entry of a host with its values, scopes and exception, and the activities of the library.
/// </summary>
internal sealed class ScimDiagnosticCapture : ILoggerProvider, ISupportExternalScope
{
    private readonly ConcurrentQueue<string> _activities = new();
    private readonly ConcurrentQueue<string> _entries = new();
    private readonly ActivityListener _listener;
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    internal ScimDiagnosticCapture()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name.StartsWith("Doka.", StringComparison.Ordinal),
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _activities.Enqueue(Describe(activity)),
        };

        ActivitySource.AddActivityListener(_listener);
    }

    internal IReadOnlyCollection<string> Activities => _activities;

    public ILogger CreateLogger(
        string categoryName
    ) => new Logger(this);

    public void Dispose() => _listener.Dispose();

    public void SetScopeProvider(
        IExternalScopeProvider scopeProvider
    ) => _scopes = scopeProvider;

    internal void Clear()
    {
        _entries.Clear();
        _activities.Clear();
    }

    /// <summary>Returns everything the host reported as one text.</summary>
    internal string Report() => string.Join('\n', _entries.Concat(_activities));

    private static string Describe(
        Activity activity
    ) => string.Join(
        ' ',
        activity
            .TagObjects
            .Concat(activity.Events.SelectMany(item => item.Tags))
            .Select(tag => tag.Key + "=" + tag.Value)
            .Prepend(activity.OperationName + " " + activity.DisplayName + " " + activity.StatusDescription));

    private void Add<TState>(
        TState state,
        Exception? exception,
        string message
    )
    {
        List<string> parts = [message, exception?.ToString() ?? string.Empty];
        if (state is IEnumerable<KeyValuePair<string, object?>> values)
        {
            parts.AddRange(values.Select(value => value.Key + "=" + value.Value));
        }

        _scopes.ForEachScope((scope, list) => list.Add(scope?.ToString() ?? string.Empty), parts);
        _entries.Enqueue(string.Join(' ', parts));
    }

    private sealed class Logger : ILogger
    {
        private readonly ScimDiagnosticCapture _capture;

        internal Logger(
            ScimDiagnosticCapture capture
        )
        {
            _capture = capture;
        }

        public IDisposable BeginScope<TState>(
            TState state
        )
            where TState : notnull => _capture._scopes.Push(state);

        public bool IsEnabled(
            LogLevel logLevel
        ) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => _capture.Add(state, exception, formatter(state, exception));
    }
}
