namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class EfScimSetProcessing<TContext> : IScimSetProcessingStore, IScimSetTerminationStore
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly TContext _db;
    private readonly EfScimStore<TContext> _owner;

    public EfScimSetProcessing(
        TContext db,
        EfScimStore<TContext> owner,
        TimeProvider clock
    )
    {
        _db = db;
        _owner = owner;
        _clock = clock;
    }

    public async Task<IReadOnlyList<string>> PendingAsync(
        ScimSetFeed feed,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        var scope = EfScimSetStore<TContext>.FeedKey(feed, true);

        return await _db
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .Where(row => row.Feed == scope && row.Processed == null && row.Content != null)
            .OrderBy(row => row.Created)
            .ThenBy(row => row.Key)
            .Take(maximum)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> ProcessAsync(
        ScimSetFeed feed,
        string id,
        Func<ScimSetItem, CancellationToken, Task<ScimSetProcessingProof>> process,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(process);

        return _owner.RunMutationAsync(
            feed.Scope,
            async (session, unitCancellationToken) =>
            {
                var row = await LocalAsync(feed, id, unitCancellationToken)
                    .ConfigureAwait(false);

                if (row?.Content is null
                    || row.Processed.HasValue)
                {
                    return false;
                }

                session.BeginHostMapping();
                var proof = await process(new ScimSetItem(row.Id, row.Content), unitCancellationToken)
                    .ConfigureAwait(false);

                ArgumentException.ThrowIfNullOrWhiteSpace(proof.ResultRevision);
                row.Processed = _clock.GetUtcNow()
                    .UtcTicks;

                row.ProcessingRevision = proof.ResultRevision;
                if (!string.IsNullOrWhiteSpace(proof.OriginalReleaseEvidence))
                {
                    row.Releasable = row.Processed;
                    row.ReleaseEvidence = proof.OriginalReleaseEvidence;
                }

                var entry = _db.Entry(row);
                entry.DetectChanges();
                session.Approve(entry);

                return true;
            },
            null,
            cancellationToken);
    }

    public Task<bool> ReleaseOriginalAsync(
        ScimSetFeed feed,
        string id,
        string processingRevision,
        string evidence,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(evidence);

        return _owner.RunMutationAsync(
            feed.Scope,
            async (session, unitCancellationToken) =>
            {
                var row = await LocalAsync(feed, id, unitCancellationToken)
                    .ConfigureAwait(false);

                if (row?.Processed is null
                    || row.ProcessingRevision != processingRevision
                    || row.Content is null
                    || row.Releasable.HasValue)
                {
                    return false;
                }

                row.Releasable = _clock.GetUtcNow()
                    .UtcTicks;

                row.ReleaseEvidence = evidence;
                var entry = _db.Entry(row);
                entry.DetectChanges();
                session.Approve(entry);

                return true;
            },
            null,
            cancellationToken);
    }

    public async Task<ScimSetEvidence?> EvidenceAsync(
        ScimSetFeed feed,
        bool incoming,
        string id,
        TimeSpan history,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(history, TimeSpan.Zero);
        var scope = EfScimSetStore<TContext>.FeedKey(feed, incoming);
        var key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, id);
        var cutoff = (_clock.GetUtcNow() - history).UtcTicks;
        var item = await _db
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .Where(row => row.Key == key
                && row.Feed == scope
                && !row.HistoryRemoved
                && (incoming
                    ? row.Processed == null || row.Processed > cutoff
                    : (row.Acknowledged ?? row.Ended) == null || (row.Acknowledged ?? row.Ended) > cutoff))
            .Select(row => new
            {
                row.Id,
                row.SubjectUri,
                row.Transaction,
                row.Created,
                row.Acknowledged,
                row.Processed,
                row.ProcessingRevision,
                row.Releasable,
                Content = row.Content != null,
                row.Attempt,
                row.Outcome,
                row.Ended,
                row.LateAcknowledged,
                row.TerminationRevision,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (item?.Id != id)
        {
            return null;
        }

        static DateTimeOffset? Date(
            long? value
        ) => value.HasValue
            ? new DateTimeOffset(value.Value, TimeSpan.Zero)
            : null;

        return new ScimSetEvidence(
            id,
            incoming,
            item.SubjectUri,
            item.Transaction,
            new DateTimeOffset(item.Created, TimeSpan.Zero),
            Date(item.Acknowledged),
            Date(item.Processed),
            item.ProcessingRevision,
            Date(item.Releasable),
            item.Content,
            item.Attempt,
            (ScimPushResult?)item.Outcome,
            Date(item.Ended),
            Date(item.LateAcknowledged),
            item.TerminationRevision);
    }

    public async Task CleanAsync(
        TimeSpan receiverHold,
        TimeSpan history,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(receiverHold, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(history, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        var now = _clock.GetUtcNow();
        var originalCutoff = (now - receiverHold).UtcTicks;
        var historyCutoff = (now - history).UtcTicks;
        var rows = _db.Set<ScimSetDelivery>();
        var originals = DueOriginals(rows, originalCutoff)
            .OrderBy(row => row.Releasable)
            .ThenBy(row => row.Key)
            .Take(maximum)
            .Select(row => row.Key);

        await ScimCleanup
            .RunAsync(
                _db,
                statementCancellationToken => rows
                    .Where(row => originals.Contains(row.Key) && row.Releasable <= originalCutoff)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(row => row.Content, (byte[]?)null),
                        statementCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        var historical = DueEvidence(rows, historyCutoff)
            .OrderBy(row => row.Created)
            .ThenBy(row => row.Key)
            .Take(maximum)
            .Select(row => row.Key);

        await ScimCleanup
            .RunAsync(
                _db,
                statementCancellationToken => rows
                    .Where(row => historical.Contains(row.Key) && row.Content == null && row.Lease == null)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(row => row.HistoryRemoved, true)
                            .SetProperty(row => row.Reason, (string?)null)
                            .SetProperty(row => row.ReleaseEvidence, (string?)null)
                            .SetProperty(row => row.Paths, (string?)null)
                            .SetProperty(row => row.ProcessingRevision, (string?)null)
                            .SetProperty(row => row.AttemptPolicy, (string?)null)
                            .SetProperty(
                                row => row.SubjectUri,
                                row => row.Ended.HasValue
                                    ? row.SubjectUri
                                    : null)
                            .SetProperty(row => row.Transaction, (string?)null)
                            .SetProperty(row => row.TerminationEvidence, (string?)null)
                            .SetProperty(row => row.RecoveryPolicy, (string?)null)
                            .SetProperty(row => row.Subject, (string?)null)
                            .SetProperty(row => row.Method, (string?)null)
                            .SetProperty(row => row.Agreement, (string?)null),
                        statementCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        var edges = _db.Set<ScimSetDependency>();
        var completed = rows
            .Where(row => row.HistoryRemoved
                && row.Lease == null
                && (row.Acknowledged != null || row.Ended != null)
                && edges.Any(edge
                    => edge.Dependent == (row.DependencyKey ?? row.Key)
                    && edge.Required != EfScimPushStore<TContext>.ClosedGap))
            .OrderBy(row => row.Key)
            .Take(maximum)
            .Select(row => row.DependencyKey ?? row.Key);

        await ScimCleanup
            .RunAsync(
                _db,
                statementCancellationToken => edges
                    .Where(edge => edge.Required != EfScimPushStore<TContext>.ClosedGap
                        && completed.Contains(edge.Dependent))
                    .ExecuteDeleteAsync(statementCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> EndAsync(
        ScimSetFeed feed,
        ScimSetTermination decision,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.DecisionRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.Evidence);
        ArgumentException.ThrowIfNullOrWhiteSpace(decision.RecoveryPolicy);
        if (decision.AcceptedLossAfter <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(decision));
        }

        var scope = EfScimSetStore<TContext>.FeedKey(feed, false);
        var key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, decision.EventId);

        return _owner.RunMutationAsync(
            feed.Scope,
            async (session, unitCancellationToken) =>
            {
                var row = await EfScimSetStore<TContext>
                    .LockedDeliveries(_db, row => row.Key == key && row.Feed == scope)
                    .SingleOrDefaultAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                if (row is null
                    || row.Id != decision.EventId
                    || row.Lease is not null
                    || row.Acknowledged.HasValue
                    || row.Ended.HasValue
                    || decision.AcceptedLossAfter > _clock.GetUtcNow() - new DateTimeOffset(row.Created, TimeSpan.Zero))
                {
                    return false;
                }

                row.Ended = _clock.GetUtcNow()
                    .UtcTicks;

                row.TerminationRevision = decision.DecisionRevision;
                row.TerminationEvidence = decision.Evidence;
                row.RecoveryPolicy = decision.RecoveryPolicy;
                row.Content = null;
                var entry = _db.Entry(row);
                entry.DetectChanges();
                session.Approve(entry);

                return true;
            },
            null,
            cancellationToken);
    }

    /// <summary>Selects the released incoming originals whose receiver hold ended at the cutoff.</summary>
    internal static IQueryable<ScimSetDelivery> DueOriginals(
        IQueryable<ScimSetDelivery> rows,
        long cutoff
    ) => rows.Where(row => row.Releasable <= cutoff && row.Processed != null && row.Content != null);

    /// <summary>Selects the closed events whose evidence is past its lifetime at the cutoff.</summary>
    internal static IQueryable<ScimSetDelivery> DueEvidence(
        IQueryable<ScimSetDelivery> rows,
        long cutoff
    ) => rows.Where(row => !row.HistoryRemoved
        && row.Content == null
        && row.Lease == null
        && (row.Processed <= cutoff || row.Acknowledged <= cutoff || row.Ended <= cutoff));

    private Task<ScimSetDelivery?> LocalAsync(
        ScimSetFeed feed,
        string id,
        CancellationToken cancellationToken
    )
    {
        var scope = EfScimSetStore<TContext>.FeedKey(feed, true);
        var key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, id);

        return EfScimSetStore<TContext>
            .LockedDeliveries(_db, row => row.Feed == scope && row.Key == key)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
