namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A clock whose processing time ends when a test says so, never by elapsed time.</summary>
internal sealed class ScimBudgetClock : TimeProvider
{
    private readonly ConcurrentQueue<Action> _timers = new();
    private long _elapsed;

    public override long GetTimestamp() => Volatile.Read(ref _elapsed);

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        var timer = new StoppedTimer();
        _timers.Enqueue(() =>
        {
            if (!timer.Disposed)
            {
                callback(state);
            }
        });

        return timer;
    }

    /// <summary>Ends every budget that runs on this clock before it returns.</summary>
    internal void End()
    {
        Interlocked.Add(
            ref _elapsed,
            TimestampFrequency
            * (long)TimeSpan.FromDays(1)
                .TotalSeconds);

        while (_timers.TryDequeue(out var fire))
        {
            fire();
        }
    }

    /// <summary>Gets the services a budget reads its clock and its limits from.</summary>
    internal ServiceProvider Services() => new ServiceCollection()
        .AddSingleton<TimeProvider>(this)
        .AddSingleton(
            new ScimOperationBudgetOptions
            {
                Read = TimeSpan.FromMinutes(1),
                Write = TimeSpan.FromMinutes(1),
            })
        .BuildServiceProvider();

    private sealed class StoppedTimer : ITimer
    {
        internal bool Disposed { get; private set; }

        public bool Change(
            TimeSpan dueTime,
            TimeSpan period
        ) => true;

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Disposed = true;

            return ValueTask.CompletedTask;
        }
    }
}
