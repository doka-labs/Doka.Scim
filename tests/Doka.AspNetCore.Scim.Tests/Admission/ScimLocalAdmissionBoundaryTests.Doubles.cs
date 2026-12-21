using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimLocalAdmissionBoundaryTests
{
    private static ScimLocalAdmission CreateWaiting(
        int capacity,
        int? queueCapacity,
        int? maximumWaitMilliseconds,
        TimeProvider clock
    )
    {
        // An unset member keeps the default of the options, which is what the default cases are about.
        var options = (queueCapacity, maximumWaitMilliseconds) switch
        {
            (null, null) => new ScimAdmissionOptions
            {
                Capacity = capacity,
                AllowWaiting = true,
            },
            ({ } queue, null) => new ScimAdmissionOptions
            {
                Capacity = capacity,
                AllowWaiting = true,
                QueueCapacity = queue,
            },
            (null, { } wait) => new ScimAdmissionOptions
            {
                Capacity = capacity,
                AllowWaiting = true,
                MaximumWait = TimeSpan.FromMilliseconds(wait),
            },
            ({ } queue, { } wait) => new ScimAdmissionOptions
            {
                Capacity = capacity,
                AllowWaiting = true,
                QueueCapacity = queue,
                MaximumWait = TimeSpan.FromMilliseconds(wait),
            },
        };

        return new ScimLocalAdmission(options, clock);
    }

    /// <summary>
    /// Enters and returns what the entry threw, failing instead of waiting forever if the entry was queued.
    /// </summary>
    private static async Task<Exception?> RecordRejectionAsync(
        ScimLocalAdmission admission,
        CancellationToken cancellationToken
    )
    {
        Task<IScimAdmissionLease> entering;
        try
        {
            entering = admission
                .EnterAsync(ScimAdmissionUse.Request, cancellationToken)
                .AsTask();
        }
        catch (ScimProtocolException failure)
        {
            return failure;
        }

        if (!entering.IsCompleted)
        {
            throw new InvalidOperationException("The entry was queued or is still pending instead of being rejected.");
        }

        return await Record.ExceptionAsync(() => entering);
    }

    private static async Task<List<IScimAdmissionLease>> HoldAsync(
        ScimLocalAdmission admission,
        int count,
        CancellationToken cancellationToken
    )
    {
        List<IScimAdmissionLease> leases = [];
        for (var index = 0; index < count; index++)
        {
            leases.Add(await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));
        }

        return leases;
    }

    /// <summary>Lets every caller reach the budget before any of them may enter, then counts the outcomes.</summary>
    private static async Task<(List<IScimAdmissionLease> Admitted, int Rejected)> RaceAsync(
        ScimLocalAdmission admission,
        int callers,
        bool immediate,
        CancellationToken cancellationToken
    )
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var missing = callers;
        var racing = Enumerable
            .Range(0, callers)
            .Select(_ => Task.Run(
                async () =>
                {
                    if (Interlocked.Decrement(ref missing) == 0)
                    {
                        ready.SetResult();
                    }

                    await start.Task;
                    if (immediate)
                    {
                        return await admission.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
                    }

                    try
                    {
                        return await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
                    }
                    catch (ScimProtocolException failure) when (failure is { Status: 503, ScimType: null })
                    {
                        return null;
                    }
                },
                cancellationToken))
            .ToArray();

        await ready.Task.WaitAsync(cancellationToken);
        start.SetResult();
        var outcomes = await Task.WhenAll(racing);
        var admitted = outcomes
            .OfType<IScimAdmissionLease>()
            .ToList();

        return (admitted, outcomes.Length - admitted.Count);
    }

    /// <summary>Stands still until a test sets the elapsed time, and never fires a timer on its own.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;

        internal List<TimeSpan> DueTimes { get; } = [];

        internal TimeSpan Elapsed
        {
            set => Interlocked.Exchange(ref _ticks, value.Ticks);
        }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            if (period != Timeout.InfiniteTimeSpan)
            {
                throw new InvalidOperationException("The admission armed a periodic timer.");
            }

            DueTimes.Add(dueTime);

            return new IdleTimer();
        }
    }

    private sealed class IdleTimer : ITimer
    {
        public bool Change(
            TimeSpan dueTime,
            TimeSpan period
        ) => true;

        public void Dispose() { }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
