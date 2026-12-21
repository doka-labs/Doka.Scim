namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class EfScimPushStore<TContext> : IScimPushStore
    where TContext : DbContext
{
    internal const string ClosedGap = "closed-gap";
    private readonly TimeProvider _clock;
    private readonly TContext _db;
    private readonly EfScimStore<TContext> _owner;

    public EfScimPushStore(
        TContext db,
        EfScimStore<TContext> owner,
        TimeProvider clock
    )
    {
        _db = db;
        _owner = owner;
        _clock = clock;
    }

    public async Task<ScimPushAttempt?> BeginAsync(
        ScimSetFeed feed,
        ScimPushPolicy policy,
        CancellationToken cancellationToken
    )
    {
        policy.Validate();
        var binding = EfScimSetStore<TContext>.FeedKey(feed, false);
        var installation = ScimIdentityReservation.KeyFor("SET", "installation", policy.InstallationId);
        var receiver = ScimIdentityReservation.KeyFor("SET", installation, policy.ReceiverCapacityId);
        var installations = policy
            .PreviousInstallations
            .Append(policy.InstallationId)
            .Distinct(StringComparer.Ordinal)
            .Select(id => ScimIdentityReservation.KeyFor("SET", "installation", id))
            .ToArray();

        var groups = policy
            .PreviousReceiverGroups
            .Append(policy.ReceiverCapacityId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var receivers = installations
            .SelectMany(id => groups.Select(group => ScimIdentityReservation.KeyFor("SET", id, group)))
            .ToArray();

        await SequenceAsync(feed, binding, cancellationToken)
            .ConfigureAwait(false);

        return await _owner
            .RunMutationAsync<ScimPushAttempt?>(
                feed.Scope,
                async session =>
                {
                    // WHY: The installation and receiver limits hold across all feeds and hosts of an installation, so
                    // every worker of the installation counts under the same lock rows.
                    await ScimCoordinationLock
                        .LockAsync(_db, installations, cancellationToken)
                        .ConfigureAwait(false);

                    var ticks = _clock.GetUtcNow()
                        .UtcTicks;

                    // WHY: Two workers must not lease the same item. The candidate is locked before the first ordinary
                    // read of the unit, so a second worker waits on it and then reads the leased row in its committed
                    // state; under repeatable read its snapshot starts only after that wait.
                    var next = await ScimRowLocking
                        .Exclusive(
                            _db,
                            Eligible(binding, policy.SerializeFeed)
                                .AsTracking()
                                .Where(row => row.Lease == null
                                    && !row.ReceiverError
                                    && (row.NextAttempt == null || row.NextAttempt <= ticks)
                                    && row.Content != null)
                                .OrderBy(row => row.NextAttempt ?? row.Created)
                                .ThenBy(row => row.Created)
                                .ThenBy(row => row.DispatchOrder)
                                .ThenBy(row => row.Key))
                        .FirstOrDefaultAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (next is null)
                    {
                        return null;
                    }

                    var owned = _db
                        .Set<ScimSetDelivery>()
                        .Where(row => row.Installation != null
                            && installations.Contains(row.Installation)
                            && row.Lease != null);

                    if (await owned
                            .CountAsync(cancellationToken)
                            .ConfigureAwait(false)
                        >= policy.InstallationLimit
                        || await owned
                            .CountAsync(
                                row => row.Receiver != null && receivers.Contains(row.Receiver),
                                cancellationToken)
                            .ConfigureAwait(false)
                        >= policy.ReceiverLimit)
                    {
                        return null;
                    }

                    var now = _clock.GetUtcNow();
                    if ((next.Outcome == (int)ScimPushResult.Unknown && !policy.ReplayUnknownOutcome)
                        || policy.MaximumAttempts <= next.Attempt
                        || (next.FirstAttempt is { } first
                            && policy.RetryBudget <= now - new DateTimeOffset(first, TimeSpan.Zero)))
                    {
                        next.ReceiverError = true;
                        next.Outcome ??= (int)ScimPushResult.Blocked;
                        Approve(session, next);

                        return null;
                    }

                    return StartAttempt(session, next, policy, installation, receiver, now);
                },
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public Task FinishAsync(
        ScimSetFeed feed,
        ScimPushPolicy policy,
        ScimPushAttempt attempt,
        ScimPushResult result,
        DateTimeOffset? retryAfter,
        CancellationToken cancellationToken
    ) => ResolveAsync(
        feed,
        policy,
        attempt.Item.Id,
        attempt.Lease,
        result,
        retryAfter,
        attempt.ObservedAt,
        attempt.InvalidRetryAfter,
        null,
        cancellationToken);

    public Task<bool> RecoverAsync(
        ScimSetFeed feed,
        ScimPushPolicy policy,
        string eventId,
        string lease,
        ScimPushStopProof proof,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(proof);

        return ResolveAsync(
            feed,
            policy,
            eventId,
            lease,
            ScimPushResult.Unknown,
            null,
            null,
            false,
            proof,
            cancellationToken);
    }

    public async Task<ScimPushState?> InspectAsync(
        ScimSetFeed feed,
        string eventId,
        CancellationToken cancellationToken
    )
    {
        var scope = EfScimSetStore<TContext>.FeedKey(feed, false);
        var key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, eventId);
        var state = await _db
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .Where(row => row.Feed == scope && row.Key == key)
            .Select(row => new
            {
                row.Id,
                row.Lease,
                row.Attempt,
                row.Started,
                row.Deadline,
                row.FailureTime,
                row.RetryAfter,
                row.InvalidRetryAfter,
                row.Window,
                row.Delay,
                row.NextAttempt,
                row.Outcome,
                row.ReceiverError,
                row.Acknowledged,
                row.Ended,
                row.AttemptPolicy,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (state is null
            || state.Id != eventId)
        {
            return null;
        }

        static DateTimeOffset? Date(
            long? ticks
        ) => ticks.HasValue
            ? new DateTimeOffset(ticks.Value, TimeSpan.Zero)
            : null;

        static TimeSpan? Span(
            long? ticks
        ) => ticks.HasValue
            ? TimeSpan.FromTicks(ticks.Value)
            : null;

        var policy = state.AttemptPolicy is null
            ? null
            : JsonSerializer.Deserialize<ScimPushPolicy>(state.AttemptPolicy);

        var waiting = !state.Ended.HasValue
            && !state.Acknowledged.HasValue
            && !await Eligible(scope, policy?.SerializeFeed ?? false)
                .AnyAsync(row => row.Key == key, cancellationToken)
                .ConfigureAwait(false);

        return new ScimPushState(
            state.Id,
            state.Lease,
            state.Attempt,
            Date(state.Started),
            Date(state.Deadline),
            Date(state.FailureTime),
            Date(state.RetryAfter),
            Span(state.Window),
            Span(state.Delay),
            Date(state.NextAttempt),
            (ScimPushResult?)state.Outcome,
            state.ReceiverError,
            Date(state.Acknowledged),
            policy?.Revision)
        {
            InvalidRetryAfter = state.InvalidRetryAfter == true,
            WaitingForPrerequisite = waiting,
        };
    }

    private ScimPushAttempt StartAttempt(
        ScimCreateSession session,
        ScimSetDelivery next,
        ScimPushPolicy policy,
        string installation,
        string receiver,
        DateTimeOffset now
    )
    {
        next.FirstAttempt ??= now.UtcTicks;
        next.Attempt = checked(next.Attempt + 1);
        next.AttemptPolicy = JsonSerializer.Serialize(policy);
        next.Lease = Guid
            .NewGuid()
            .ToString("N");

        next.Installation = installation;
        next.Receiver = receiver;
        next.Attempted = true;
        next.Started = now.UtcTicks;
        next.Deadline = (now + policy.AttemptTimeout).UtcTicks;
        Approve(session, next);

        return new ScimPushAttempt(
            new ScimSetItem(
                next.Id,
                next.Content ?? throw new InvalidOperationException("A pushable publication keeps its original."),
                SubjectUri: next.SubjectUri),
            next.Lease,
            next.Attempt,
            now,
            new DateTimeOffset(next.Deadline.Value, TimeSpan.Zero)) { TraceParent = next.TraceParent };
    }

    private IQueryable<ScimSetDelivery> Eligible(
        string feed,
        bool serialize
    )
    {
        var all = _db.Set<ScimSetDelivery>();
        var missing = _db
            .Set<ScimSetDependency>()
            .Where(edge => edge.Evidence == null
                && !all.Any(receipt => receipt.Feed == feed
                    && receipt.Acknowledged != null
                    && receipt.Ended == null
                    && (receipt.Key == edge.Required || receipt.CreationProof == edge.Required)));

        return all.Where(row => row.Feed == feed
            && row.Acknowledged == null
            && row.Ended == null
            && row.DispatchOrder != null
            && !missing.Any(edge => edge.Dependent == row.DependencyKey)
            && !all.Any(prior => prior.Feed == feed
                && prior.Key != row.Key
                && prior.Acknowledged == null
                && (prior.Ended == null
                    || !_db
                        .Set<ScimSetDependency>()
                        .Any(evidence => evidence.Dependent == (prior.DependencyKey ?? prior.Key)
                            && evidence.Required == ClosedGap
                            && evidence.Evidence != null))
                && (serialize
                    || row.SubjectUri == null
                    || prior.SubjectUri == null
                    || prior.SubjectUri == row.SubjectUri)
                && prior.DispatchOrder < row.DispatchOrder));
    }

    /// <summary>Numbers the committed items of the feed in a unit of its own.</summary>
    /// <remarks>
    /// The numbering reads the feed, so it runs before the unit that reads the feed order; that unit then still takes
    /// its locks before its first ordinary read. The numbering only fills missing orders, so a run that loses a
    /// serialization conflict to a concurrent change of an item runs again.
    /// </remarks>
    private Task<bool> SequenceAsync(
        ScimSetFeed feed,
        string binding,
        CancellationToken cancellationToken
    ) => _owner.RunReplayableMutationAsync(
        feed.Scope,
        async _ =>
        {
            await EfScimSetStore<TContext>
                .SequenceAsync(_db, binding, cancellationToken)
                .ConfigureAwait(false);

            return true;
        },
        cancellationToken);

    private void Approve(
        ScimCreateSession session,
        ScimSetDelivery row
    )
    {
        var entry = _db.Entry(row);
        entry.DetectChanges();
        session.Approve(entry);
    }
}
