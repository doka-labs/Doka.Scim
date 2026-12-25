namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Runs with the system clock and lets a test move its monotonic time forward at a chosen moment.</summary>

// WHY: A timer that is due after a jump fires before the jump returns, so a deadline has taken effect by the time the
// code that jumped goes on.
internal sealed class ScimJumpClock : TimeProvider
{
    private readonly List<JumpTimer> _timers = [];
    private long _offset;

    public override long GetTimestamp() => System.GetTimestamp() + Interlocked.Read(ref _offset);

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        var timer = new JumpTimer(this, callback, state, dueTime, period);
        lock (_timers)
        {
            _timers.Add(timer);
        }

        return timer;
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
        private TimeSpan _period;

        internal JumpTimer(
            ScimJumpClock clock,
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            _clock = clock;
            _callback = callback;
            _state = state;
            _inner = System.CreateTimer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            Change(dueTime, period);
        }

        public bool Change(
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            lock (_inner)
            {
                _period = period;
                _dueAt = dueTime == Timeout.InfiniteTimeSpan
                    ? null
                    : _clock.GetTimestamp() + (long)(dueTime.TotalSeconds * _clock.TimestampFrequency);

                return _inner.Change(dueTime, Timeout.InfiniteTimeSpan);
            }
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
                    _inner.Change(remaining, Timeout.InfiniteTimeSpan);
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
                    _inner.Change(_period, Timeout.InfiniteTimeSpan);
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
