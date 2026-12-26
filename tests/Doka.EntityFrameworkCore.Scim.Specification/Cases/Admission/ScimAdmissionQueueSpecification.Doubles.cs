using System.Threading.Channels;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    /// <summary>Stands still until a test sets the time, and parks every delay until the test resumes it.</summary>
    private sealed class ParkingClock : TimeProvider
    {
        private readonly Channel<ParkedTimer> _parked = Channel.CreateUnbounded<ParkedTimer>();
        private TaskCompletionSource _nextPark = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private long _ticks = new DateTimeOffset(
            2026,
            1,
            1,
            0,
            0,
            0,
            TimeSpan.Zero).UtcTicks;

        /// <summary>Completes with the next delay that parks after this was read.</summary>
        internal Task NextPark => Volatile.Read(ref _nextPark)
            .Task;

        internal DateTimeOffset Now
        {
            get => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
            set => Interlocked.Exchange(ref _ticks, value.UtcTicks);
        }

        /// <summary>Gets or sets how far the wall clock was set away from the elapsed time.</summary>
        internal TimeSpan WallClockOffset { get; set; }

        // WHY: Elapsed time has to follow the time the test sets, not the real time the test takes.
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => Now + WallClockOffset;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            var timer = new ParkedTimer(callback, state);

            // WHY: The park is announced before the timer is handed out, so a reader of NextPark that already
            // received this timer waits for the next park instead of this one.
            Interlocked
                .Exchange(ref _nextPark, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))
                .SetResult();

            _parked.Writer.TryWrite(timer);

            return timer;
        }

        internal ValueTask<ParkedTimer> ParkedAsync(
            CancellationToken cancellationToken
        ) => _parked.Reader.ReadAsync(cancellationToken);
    }

    private sealed class ParkedTimer : ITimer
    {
        private readonly TimerCallback _callback;
        private readonly object? _state;

        internal ParkedTimer(
            TimerCallback callback,
            object? state
        )
        {
            _callback = callback;
            _state = state;
        }

        public bool Change(
            TimeSpan dueTime,
            TimeSpan period
        ) => true;

        public void Dispose() { }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        internal void Resume() => _callback(_state);
    }

    /// <summary>
    /// Holds the first admission read of every participant until all of them have arrived, so their updates
    /// compete for the same state instead of running one after the other.
    /// </summary>
    private sealed class StartingLine : DbCommandInterceptor
    {
        private int _missing;
        private TaskCompletionSource? _start;

        internal void Arm(
            int participants
        )
        {
            _missing = participants;
            Volatile.Write(ref _start, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Volatile.Read(ref _start) is { } start)
            {
                if (Interlocked.Decrement(ref _missing) == 0)
                {
                    start.SetResult();
                }

                // WHY: A participant that never arrives fails the case instead of blocking the run.
                await start.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }

    /// <summary>
    /// Holds the admission reads of its node while closed and tells when the first one arrived, so a case can
    /// let another node commit before this node reads.
    /// </summary>
    private sealed class ReadGate : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource? _opened;

        internal Task Arrived => _arrived.Task;

        internal void Close() => Volatile.Write(
            ref _opened,
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

        internal void Open() => Volatile
            .Read(ref _opened)
            ?.TrySetResult();

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Volatile.Read(ref _opened) is { } opened)
            {
                _arrived.TrySetResult();

                // WHY: A gate that is never opened fails the case instead of blocking the run.
                await opened.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }

    private sealed class Context : DbContext
    {
        public Context(
            DbContextOptions<Context> options
        ) : base(options) { }
    }
}
