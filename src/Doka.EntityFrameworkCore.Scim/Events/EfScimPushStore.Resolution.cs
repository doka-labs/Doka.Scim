namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimPushStore<TContext>
{
    private async Task<bool> RecordEvidenceAsync(
        ScimCreateSession session,
        ScimSetDelivery row,
        string kind,
        Guid proof,
        CancellationToken cancellationToken
    )
    {
        var dependent = row.DependencyKey ?? row.Key;
        if (await _db
            .Set<ScimSetDependency>()
            .AnyAsync(edge => edge.Dependent == dependent && edge.Required == kind, cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        session.Approve(
            _db.Add(
                new ScimSetDependency
                {
                    Dependent = dependent,
                    Required = kind,
                    Evidence = proof.ToString("N"),
                }));

        return true;
    }

    private Task<bool> ResolveAsync(
        ScimSetFeed feed,
        ScimPushPolicy current,
        string eventId,
        string lease,
        ScimPushResult result,
        DateTimeOffset? retryAfter,
        DateTimeOffset? observedAt,
        bool invalidRetryAfter,
        ScimPushFailure? failure,
        ScimPushStopProof? proof,
        CancellationToken cancellationToken
    )
    {
        var scope = EfScimSetStore<TContext>.FeedKey(feed, false);
        var key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, eventId);

        return _owner.RunMutationAsync(
            feed.Scope,
            async (session, unitCancellationToken) =>
            {
                var row = await EfScimSetStore<TContext>
                    .LockedDeliveries(_db, r => r.Key == key)
                    .SingleOrDefaultAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                if (row is null
                    || row.Feed != scope
                    || row.Id != eventId)
                {
                    return false;
                }

                var custody = "uncertain-" + lease;
                if (row.Lease != lease)
                {
                    return await AcknowledgeLateAsync(
                            session,
                            row,
                            custody,
                            result,
                            proof,
                            observedAt,
                            unitCancellationToken)
                        .ConfigureAwait(false);
                }

                if (row.AttemptPolicy is null)
                {
                    return false;
                }

                var policy = ScimJsonValues.Required<ScimPushPolicy>(row.AttemptPolicy);
                var now = _clock.GetUtcNow();
                if ((policy.InstallationId != current.InstallationId
                        && !current.PreviousInstallations.Contains(policy.InstallationId, StringComparer.Ordinal))
                    || (policy.ReceiverCapacityId != current.ReceiverCapacityId
                        && !current.PreviousReceiverGroups.Contains(policy.ReceiverCapacityId, StringComparer.Ordinal))
                    || (proof is not null
                        && (row.Deadline > now.UtcTicks
                            || !await proof(feed, eventId, lease, unitCancellationToken)
                                .ConfigureAwait(false))))
                {
                    return false;
                }

                if (result == ScimPushResult.Unknown
                    && Guid.TryParseExact(lease, "N", out var physicalAttempt))
                {
                    await RecordEvidenceAsync(session, row, custody, physicalAttempt, unitCancellationToken)
                        .ConfigureAwait(false);
                }

                row.Lease = null;
                if (row.Acknowledged.HasValue
                    || row.Ended.HasValue)
                {
                    Approve(session, row);
                    return true;
                }

                RecordOutcome(
                    row,
                    policy,
                    result,
                    retryAfter,
                    observedAt ?? now,
                    invalidRetryAfter,
                    failure,
                    now);

                Approve(session, row);

                return true;
            },
            null,
            cancellationToken);
    }

    /// <summary>Accepts a confirmation that arrives after the lease moved on, when the uncertain custody of that
    /// attempt was recorded with evidence.</summary>
    private async Task<bool> AcknowledgeLateAsync(
        ScimCreateSession session,
        ScimSetDelivery row,
        string custody,
        ScimPushResult result,
        ScimPushStopProof? proof,
        DateTimeOffset? observedAt,
        CancellationToken cancellationToken
    )
    {
        if (proof is not null
            || result != ScimPushResult.Confirmed
            || row.HistoryRemoved
            || !await _db
                .Set<ScimSetDependency>()
                .AnyAsync(
                    edge => edge.Dependent == (row.DependencyKey ?? row.Key)
                        && edge.Required == custody
                        && edge.Evidence != null,
                    cancellationToken)
                .ConfigureAwait(false))
        {
            return false;
        }

        var receiptTime = (observedAt ?? _clock.GetUtcNow()).UtcTicks;
        if (row.Ended.HasValue)
        {
            row.LateAcknowledged ??= receiptTime;
        }
        else
        {
            row.Acknowledged ??= receiptTime;
        }

        Approve(session, row);

        return true;
    }

    /// <summary>Records a physical attempt's result and, for a retryable failure, schedules the next jittered
    /// attempt.</summary>
    private static void RecordOutcome(
        ScimSetDelivery row,
        ScimPushPolicy policy,
        ScimPushResult result,
        DateTimeOffset? retryAfter,
        DateTimeOffset observed,
        bool invalidRetryAfter,
        ScimPushFailure? failure,
        DateTimeOffset now
    )
    {
        row.Outcome = (int)result;
        row.Failure = (int?)failure;
        if (result == ScimPushResult.Confirmed)
        {
            row.Acknowledged ??= now.UtcTicks;
        }
        else
        {
            row.FailureTime = observed.UtcTicks;
            row.InvalidRetryAfter = invalidRetryAfter;
            row.RetryAfter = retryAfter?.UtcTicks;
            if (result == ScimPushResult.Blocked
                || (result == ScimPushResult.Unknown && !policy.ReplayUnknownOutcome)
                || policy.MaximumAttempts <= row.Attempt
                || policy.RetryBudget
                <= now
                - new DateTimeOffset(
                    row.FirstAttempt
                    ?? throw new InvalidOperationException("An attempted push records its first attempt."),
                    TimeSpan.Zero))
            {
                row.ReceiverError = true;
            }

            if (result != ScimPushResult.Blocked)
            {
                var window = policy.Window(row.Attempt);
                var fraction = policy.JitterMinimum
                    + (policy.JitterMaximum - policy.JitterMinimum) * (decimal)Random.Shared.NextDouble();

                var jitter = Math.Max(1L, (long)decimal.Ceiling(window.Ticks * fraction));
                var start = Math.Max(
                    observed.UtcTicks,
                    policy.HonorRetryAfter
                        ? retryAfter?.UtcTicks ?? 0
                        : 0);

                row.Window = window.Ticks;
                row.Delay = jitter;
                if (start > DateTimeOffset.MaxValue.UtcTicks - jitter)
                {
                    row.ReceiverError = true;
                    row.NextAttempt = null;
                }
                else
                {
                    row.NextAttempt = start + jitter;
                }
            }
        }
    }
}
