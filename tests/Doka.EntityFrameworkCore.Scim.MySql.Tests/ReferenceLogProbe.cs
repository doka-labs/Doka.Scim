namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

internal sealed class ReferenceLogProbe : ILoggerProvider, ILogger, ISupportExternalScope
{
    internal const string Marker = "reference-log-fixture";
    private int _disclosures;
    private int _events;
    private int _passwordAdmissions;
    private IExternalScopeProvider? _scopes;

    internal int PasswordAdmissions => Volatile.Read(ref _passwordAdmissions);
    internal int Events => Volatile.Read(ref _events);
    internal int Disclosures => Volatile.Read(ref _disclosures);

    public bool IsEnabled(
        LogLevel logLevel
    ) => true;

    public IDisposable? BeginScope<TState>(
        TState state
    )
        where TState : notnull => null;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        Interlocked.Increment(ref _events);
        if (eventId is { Id: 1645, Name: "PasswordFilterAdmission" })
        {
            Interlocked.Increment(ref _passwordAdmissions);
        }

        Check(formatter(state, exception));
        Check(state);
        Check(exception);
        _scopes?.ForEachScope(static (scope, probe) => probe.Check(scope), this);
    }

    public ILogger CreateLogger(
        string categoryName
    ) => this;

    public void Dispose() { }

    public void SetScopeProvider(
        IExternalScopeProvider scopeProvider
    ) => _scopes = scopeProvider;

    private void Check(
        object? value
    )
    {
        if (value
                ?.ToString()
                ?.Contains(Marker, StringComparison.Ordinal)
            == true
            || (value is IEnumerable<KeyValuePair<string, object?>> fields
                && fields.Any(field => field
                        .Value
                        ?.ToString()
                        ?.Contains(Marker, StringComparison.Ordinal)
                    == true)))
        {
            Interlocked.Increment(ref _disclosures);
        }
    }
}
