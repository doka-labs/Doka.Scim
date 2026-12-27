namespace Doka.Scim.Protocol.Async;

internal sealed partial class ScimAsyncExecutor
{
    // WHY: The first entry is the operation the scan picked; the others are the parts of its dependency component.
    private readonly List<OpenAttempt> _attempts = [];

    /// <summary>Selects the due operations that wait for no earlier part of their Bulk request.</summary>
    private ScimAsyncDueFilter InTurn() => new(_clock.GetUtcNow(), DateTimeOffset.MinValue);

    /// <summary>
    ///     Selects the due Bulk parts past their retry lifetime that an earlier part without a grant may still hold.
    /// </summary>
    private ScimAsyncDueFilter Overdue()
    {
        var now = _clock.GetUtcNow();

        return new ScimAsyncDueFilter(
            now,
            now - DateTimeOffset.MinValue > _options.RetryLifetime
                ? now - _options.RetryLifetime
                : DateTimeOffset.MinValue,
            OnlyWaiting: true);
    }

    private void Track(
        ScimAsyncRecord record
    ) => _attempts.Add(new OpenAttempt(record));

    private OpenAttempt AttemptOf(
        ScimAsyncIntent intent
    ) => _attempts.Single(attempt => attempt.State.Intent.TransactionId == intent.TransactionId);

    // WHY: The claim is recorded where the execution is certain to start, after the caller and its access were
    // restored. Its due time covers the whole write budget: a worker that stops without a word gives the operation
    // back only after an attempt of it can no longer be running.
    /// <summary>
    ///     Takes the operations for this attempt, all of them or none. Returns false when another attempt took or
    ///     completed one of them meanwhile.
    /// </summary>
    private async Task<bool> ClaimAsync(
        IServiceProvider services,
        IReadOnlyList<ScimAsyncIntent> intents,
        CancellationToken cancellationToken
    )
    {
        var claimed = intents
            .Select(AttemptOf)
            .ToArray();

        var provisional = NextAttempt(ScimOperationBudget.WriteWindow(services));
        if (!await services
            .GetRequiredService<IScimAsyncStore>()
            .ClaimAsync(
                claimed
                    .Select(attempt => attempt.State)
                    .ToArray(),
                provisional,
                cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        foreach (var attempt in claimed)
        {
            attempt.Claim(provisional);
        }

        return true;
    }

    // WHY: The terminal state is already committed together with the effect, so it needs no schedule.
    private void Settle(
        ScimAsyncIntent intent
    ) => AttemptOf(intent)
        .Settled = true;

    /// <summary>Marks an operation that failed at nothing and only waits for an earlier part of its request.</summary>
    private void AwaitEarlierPart(
        ScimAsyncIntent intent
    ) => AttemptOf(intent)
        .AwaitsEarlierPart = true;

    // WHY: Each attempt that ends without a terminal state schedules the next one, whether it failed before or after
    // its claim. The store applies the change only to the state this attempt read or created, so a slow worker cannot
    // move the date of a newer attempt. When this write fails, a claimed operation returns at the provisional time of
    // its claim, and an unclaimed one is still due.
    private async Task ScheduleAsync(
        IScimAsyncStore store,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var open = _attempts
                .Where(attempt => !attempt.Settled)
                .ToArray();

            if (open.Length == 0)
            {
                return;
            }

            var next = NextAttempt(TimeSpan.Zero);
            foreach (var attempt in open)
            {
                if (attempt.Claimed)
                {
                    await store
                        .ReleaseClaimAsync(attempt.State, next, cancellationToken)
                        .ConfigureAwait(false);
                }
                else if (attempt == _attempts[0])
                {
                    await store
                        .PostponeAsync(attempt.State, next, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch when (!cancellationToken.IsCancellationRequested)
        {
            // WHY: The exception stays out of the log because store exceptions can carry protected request data.
            OperationFailure(_logger);
        }
        finally
        {
            _attempts.Clear();
        }
    }

    /// <summary>Draws when the picked operation is attempted again, seen from the end of the occupied time.</summary>
    private DateTimeOffset NextAttempt(
        TimeSpan occupied
    )
    {
        var picked = _attempts[0];
        var from = Later(_clock.GetUtcNow(), occupied);

        // WHY: Random waits in the upper half of the window keep hosts and operations that failed together apart, and
        // still leave the provider at least half of the window to recover.
        var next = Later(
            from,
            _options.RetryWait(
                picked.AwaitsEarlierPart
                    ? 1
                    : picked.AttemptsBefore + 1,
                _host.Jitter()));

        // WHY: A deadline changes what the next attempt does, so the attempt is not left waiting past it. A deadline
        // that has passed changes nothing any more and must not pull the attempt forward again and again.
        foreach (var attempt in _attempts)
        {
            next = Earlier(Later(attempt.Accepted, _options.RetryLifetime), next);
            next = Earlier(attempt.State.Intent.SensitiveBodyExpires, next);
        }

        return next;

        DateTimeOffset Earlier(
            DateTimeOffset? deadline,
            DateTimeOffset current
        ) => deadline is { } instant && instant > from && instant < current
            ? instant
            : current;
    }

    private static DateTimeOffset Later(
        DateTimeOffset instant,
        TimeSpan delay
    ) => delay < DateTimeOffset.MaxValue - instant
        ? instant + delay
        : DateTimeOffset.MaxValue;

    /// <summary>The state of one operation this worker processes right now.</summary>
    private sealed class OpenAttempt
    {
        internal OpenAttempt(
            ScimAsyncRecord record
        )
        {
            State = new ScimAsyncAttempt(record.Intent, record.Attempts, record.NextAttempt);
            Accepted = record.Accepted;
            AttemptsBefore = record.Attempts;
        }

        internal ScimAsyncAttempt State { get; private set; }

        internal DateTimeOffset Accepted { get; }

        internal int AttemptsBefore { get; }

        internal bool Claimed { get; private set; }

        internal bool Settled { get; set; }

        internal bool AwaitsEarlierPart { get; set; }

        internal void Claim(
            DateTimeOffset provisional
        )
        {
            State = State with
            {
                Number = State.Number + 1,
                Due = provisional,
            };

            Claimed = true;
        }
    }
}
