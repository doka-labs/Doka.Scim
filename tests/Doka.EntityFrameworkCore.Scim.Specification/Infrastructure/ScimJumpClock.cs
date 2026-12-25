namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Moves its monotonic time and its timers only when a test jumps forward.</summary>

// WHY: The clock stands still between two jumps, so the speed of the machine cannot use up a deadline. A timer that is
// due after a jump fires before the jump returns, so a deadline has taken effect by the time the code that jumped goes
// on. A host whose background workers wait for this clock needs one that also runs with the system clock.
internal sealed class ScimJumpClock : TimeProvider
{
    private readonly bool _runs;
    private readonly List<JumpTimer> _timers = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _offset;

    internal ScimJumpClock(
        bool runs = false
    )
    {
        _runs = runs;
    }

    public override long GetTimestamp() => (_runs
            ? System.GetTimestamp()
            : 0)
        + Interlocked.Read(ref _offset);

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        var timer = new JumpTimer(this, callback, state);

        // WHY: The clock knows the timer before it is due at a time, so a jump in between cannot miss it.
        lock (_timers)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);

        return timer;
    }

    /// <summary>Completes once a deadline of exactly this length is running.</summary>
    internal async Task PendingAsync(
        TimeSpan dueTime,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            Task changed;
            lock (_timers)
            {
                if (_timers.Any(timer => timer.IsPending(dueTime)))
                {
                    return;
                }

                changed = _changed.Task;
            }

            await changed.WaitAsync(cancellationToken);
        }
    }

    internal void Jump(
        TimeSpan by
    )
    {
        Interlocked.Add(ref _offset, (long)(by.TotalSeconds * TimestampFrequency));
        JumpTimer[] timers;
        lock (_timers)
        {
            timers = [.. _timers];
        }

        foreach (var timer in timers)
        {
            timer.Catch();
        }
    }

    private void Report()
    {
        TaskCompletionSource changed;
        lock (_timers)
        {
            changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.TrySetResult();
    }

    private void Forget(
        JumpTimer timer
    )
    {
        lock (_timers)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class JumpTimer : ITimer
    {
        private readonly TimerCallback _callback;
        private readonly ScimJumpClock _clock;
        private readonly ITimer _inner;
        private readonly object? _state;
        private long? _dueAt;
        private TimeSpan _dueTime;
        private TimeSpan _period;

        internal JumpTimer(
            ScimJumpClock clock,
            TimerCallback callback,
            object? state
        )
        {
            _clock = clock;
            _callback = callback;
            _state = state;
            _inner = System.CreateTimer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public bool Change(
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            bool changed;
            lock (_inner)
            {
                _period = period;
                _dueTime = dueTime;
                _dueAt = dueTime == Timeout.InfiniteTimeSpan
                    ? null
                    : _clock.GetTimestamp() + (long)(dueTime.TotalSeconds * _clock.TimestampFrequency);

                changed = Arm(dueTime);
            }

            _clock.Report();

            return changed;
        }

        public void Dispose()
        {
            _clock.Forget(this);
            _inner.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            _clock.Forget(this);
            return _inner.DisposeAsync();
        }

        internal bool IsPending(
            TimeSpan dueTime
        )
        {
            lock (_inner)
            {
                return _dueAt is not null && _dueTime == dueTime;
            }
        }

        // WHY: On a clock that stands still only a jump reaches a later due time.
        private bool Arm(
            TimeSpan dueTime
        ) => _inner.Change(
            _clock._runs || dueTime == TimeSpan.Zero
                ? dueTime
                : Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);

        internal void Catch()
        {
            lock (_inner)
            {
                if (_dueAt is not { } dueAt)
                {
                    return;
                }

                var remaining =
                    TimeSpan.FromSeconds((dueAt - _clock.GetTimestamp()) / (double)_clock.TimestampFrequency);

                if (remaining > TimeSpan.Zero)
                {
                    Arm(remaining);
                    return;
                }
            }

            Fire();
        }

        private void Fire()
        {
            lock (_inner)
            {
                if (_dueAt is null)
                {
                    return;
                }

                if (_period > TimeSpan.Zero
                    && _period != Timeout.InfiniteTimeSpan)
                {
                    _dueAt = _clock.GetTimestamp() + (long)(_period.TotalSeconds * _clock.TimestampFrequency);
                    Arm(_period);
                }
                else
                {
                    _dueAt = null;
                    _inner.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                }
            }

            _callback(_state);
        }
    }
}
