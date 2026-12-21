using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncOperationSpecification<TServer>
{
    /// <summary>A clock that stands still until a delay asks for time, and then moves by exactly that delay.</summary>
    private sealed class StepClock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _now);

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            Interlocked.Add(ref _now, dueTime.Ticks);

            // WHY: The delay stores its timer after this call returns, so the callback runs on its own work item.
            ThreadPool.QueueUserWorkItem(_ => callback(state));

            return new Elapsed();
        }

        private sealed class Elapsed : ITimer
        {
            public bool Change(
                TimeSpan dueTime,
                TimeSpan period
            ) => false;

            public void Dispose() { }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>
    ///     The channel's budget, recording on the channel's clock when each poll for a result asks for a permit.
    /// </summary>
    private sealed class RecordingAdmission : IScimAdmissionCoordinator
    {
        private readonly StepClock _clock;
        private readonly ScimLocalAdmission _inner = new(new ScimAdmissionOptions(), TimeProvider.System);
        private readonly List<TimeSpan> _reads = [];

        internal RecordingAdmission(
            StepClock clock
        )
        {
            _clock = clock;
        }

        internal IReadOnlyList<TimeSpan> Reads
        {
            get
            {
                lock (_reads)
                {
                    return [.. _reads];
                }
            }
        }

        public ValueTask<IScimAdmissionLease> EnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => _inner.EnterAsync(use, cancellationToken);

        public ValueTask<IScimAdmissionLease?> TryEnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        )
        {
            if (use == ScimAdmissionUse.Request)
            {
                lock (_reads)
                {
                    _reads.Add(TimeSpan.FromTicks(_clock.GetTimestamp()));
                }
            }

            return _inner.TryEnterAsync(use, cancellationToken);
        }
    }
}
