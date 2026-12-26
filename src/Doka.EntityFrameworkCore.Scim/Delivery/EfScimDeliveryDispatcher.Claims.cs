namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimDeliveryDispatcher<TContext>
{
    private async Task<ClaimResult> ClaimAsync(
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        if (!await EnsureCurrentPolicyAsync(session, cancellationToken)
            .ConfigureAwait(false))
        {
            return new ClaimResult(ScimDeliveryProgress.Idle);
        }

        var now = _clock.GetUtcNow()
            .UtcTicks;

        if (await Context
                .Set<ScimDeliveryMessage>()
                .CountAsync(
                    row => row.Destination == _destination && row.State == ScimDeliveryState.Claimed && row.Due > now,
                    cancellationToken)
                .ConfigureAwait(false)
            >= _options.Parallelism)
        {
            return new ClaimResult(ScimDeliveryProgress.Idle);
        }

        var item = await ClaimableMessages(now)
            .AsTracking()
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (item is null)
        {
            return new ClaimResult(ScimDeliveryProgress.Idle);
        }

        if (_options.MaximumAge is { } age
            && now >= Add(item.Created, age))
        {
            item.Uncertain |= item.State == ScimDeliveryState.Claimed;
            item.State = item.Uncertain
                ? ScimDeliveryState.Unknown
                : ScimDeliveryState.Blocked;

            item.OutcomeReason = "maximum-age";
            item.Claim = null;
            Approve(session, item);
            await DetectBlockAsync(session, item, now, cancellationToken)
                .ConfigureAwait(false);

            return new ClaimResult(ScimDeliveryProgress.Blocked, item);
        }

        var expiredClaim = item.State == ScimDeliveryState.Claimed;
        item.Uncertain |= expiredClaim;
        if ((expiredClaim && !_receiver.CanRepeatUnknown)
            || !WithinBudget(item, now))
        {
            item.State = item.Uncertain
                ? ScimDeliveryState.Unknown
                : ScimDeliveryState.Blocked;

            item.OutcomeReason = expiredClaim
                ? "lease-expired"
                : "budget";

            item.Claim = null;
            Approve(session, item);
            await DetectBlockAsync(session, item, now, cancellationToken)
                .ConfigureAwait(false);

            return new ClaimResult(ScimDeliveryProgress.Blocked, item);
        }

        item.FirstAttempt ??= now;
        item.Attempts++;
        item.State = ScimDeliveryState.Claimed;
        item.Claim = Guid
            .NewGuid()
            .ToString("N");

        item.Due = Add(now, _options.Lease);
        Approve(session, item);

        var payload = item.Payload
            ?? throw new InvalidOperationException("A claimable delivery message keeps its payload.");

        payload = await WithoutEndedMaintenanceAsync(payload, cancellationToken)
            .ConfigureAwait(false);

        return new ClaimResult(
            ScimDeliveryProgress.Retrying,
            item,
            new Claim(item.Operation(), item.Claim, item.Fields, payload, item.CollectionKey, item.TraceParent));
    }

    /// <summary>Due messages that are next in their stream and whose prerequisite streams are confirmed.</summary>
    private IQueryable<ScimDeliveryMessage> ClaimableMessages(
        long now
    )
    {
        var all = Context.Set<ScimDeliveryMessage>();
        var streams = Context.Set<ScimDeliveryStreamRecord>();
        var dependencies = Context.Set<ScimDeliveryDependency>();

        return from row in all
            join stream in streams on row.Stream equals stream.Id
            where row.Pipeline == _pipeline
                && (row.State == ScimDeliveryState.Pending || row.State == ScimDeliveryState.Claimed)
                && row.Due <= now
                && row.Sequence == stream.ConfirmedSequence + 1
                && !dependencies.Any(link => link.Message == row.Id
                    && !streams.Any(prior
                        => prior.Id == link.Requires
                        && prior.ConfirmedRevision >= link.MinimumRevision
                        && (!link.RequireLive || !prior.Tombstoned)))
            orderby row.Due, row.Id
            select row;
    }

    private async Task<ScimDeliveryProgress> FinishAsync(
        ScimCreateSession session,
        Claim claim,
        ScimTargetResult result,
        string? reason,
        CancellationToken cancellationToken
    )
    {
        if (!await EnsureCurrentPolicyAsync(session, cancellationToken)
            .ConfigureAwait(false))
        {
            return ScimDeliveryProgress.ClaimLost;
        }

        var item = await Context
            .Set<ScimDeliveryMessage>()
            .AsTracking()
            .SingleOrDefaultAsync(row => row.Id == claim.Operation.MessageId, cancellationToken)
            .ConfigureAwait(false);

        if (item is null
            || item.State != ScimDeliveryState.Claimed
            || item.Claim != claim.Token)
        {
            return ScimDeliveryProgress.ClaimLost;
        }

        var now = _clock.GetUtcNow()
            .UtcTicks;

        item.Claim = null;
        if (result.Outcome == ScimTargetOutcome.Confirmed)
        {
            var stream = await Context
                .Set<ScimDeliveryStreamRecord>()
                .AsTracking()
                .SingleAsync(row => row.Id == item.Stream, cancellationToken)
                .ConfigureAwait(false);

            if (stream.ConfirmedSequence != item.Sequence - 1)
            {
                throw new InvalidOperationException(
                    "The acknowledgement does not follow the confirmed target sequence.");
            }

            stream.ConfirmedSequence = item.Sequence;
            stream.ConfirmedRevision = item.ResourceRevision ?? stream.ConfirmedRevision;
            stream.Tombstoned = item.Deleted;
            session.Approve(Context.Entry(stream));
            item.Uncertain = false;
            item.State = ScimDeliveryState.Confirmed;
            item.OutcomeReason = null;
            item.EvidenceId = result.EvidenceId?.ToString("N");
            item.Finished = now;
            if (_options.PayloadRetention == TimeSpan.Zero)
            {
                item.Payload = null;
            }

            Approve(session, item);

            return ScimDeliveryProgress.Confirmed;
        }

        item.OutcomeReason = reason
            ?? result.Reason
            ?? result.Outcome switch
            {
                ScimTargetOutcome.Transient => "transient",
                ScimTargetOutcome.Permanent => "permanent",
                _ => "unknown",
            };

        var uncertain = result.Outcome != ScimTargetOutcome.Transient && result.Outcome != ScimTargetOutcome.Permanent;
        item.Uncertain |= uncertain;
        var retry = result.Outcome == ScimTargetOutcome.Transient || (uncertain && _receiver.CanRepeatUnknown);
        var due = Add(now, NextDelay(item.Attempts, result.RetryAfter));
        if (retry && WithinBudget(item, due))
        {
            item.Due = due;
            item.State = ScimDeliveryState.Pending;
            Approve(session, item);

            return ScimDeliveryProgress.Retrying;
        }

        item.State = item.Uncertain
            ? ScimDeliveryState.Unknown
            : ScimDeliveryState.Blocked;

        Approve(session, item);
        await DetectBlockAsync(session, item, now, cancellationToken)
            .ConfigureAwait(false);

        return ScimDeliveryProgress.Blocked;
    }

    private sealed record ClaimResult(
        ScimDeliveryProgress Progress,
        ScimDeliveryMessage? Item = null,
        Claim? Claim = null
    );

    private sealed record Claim(
        ScimTargetOperation Operation,
        string Token,
        string Fields,
        string Payload,
        string? CollectionKey,
        string? TraceParent
    );
}
