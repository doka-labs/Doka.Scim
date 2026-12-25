namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimPushStore<TContext>
{
    public async Task<bool> ApplyOrderProofAsync(
        ScimSetFeed feed,
        string eventId,
        Func<ScimSetFeed, string, CancellationToken, Task<ScimPushOrderEvidence?>> verify,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(verify);
        var scope = EfScimSetStore<TContext>.FeedKey(feed, false);
        var key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, eventId);

        // WHY: The proof needs the feed order of the item, so the committed items are numbered first.
        await SequenceAsync(feed, scope, cancellationToken)
            .ConfigureAwait(false);

        return await _owner
            .RunMutationAsync(
                feed.Scope,
                (session, unitCancellationToken) => ApplyOrderProofInSessionAsync(
                    session,
                    feed,
                    eventId,
                    scope,
                    key,
                    verify,
                    unitCancellationToken),
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> ResumeAsync(
        ScimSetFeed feed,
        string eventId,
        ScimPushPolicy policy,
        Func<ScimSetFeed, string, string, CancellationToken, Task<Guid?>> verify,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(verify);
        policy.Validate();

        return ResumeCoreAsync(
            feed,
            eventId,
            row => policy.MaximumAttempts <= row.Attempt
                || (row.FirstAttempt is { } first
                    && policy.RetryBudget <= _clock.GetUtcNow() - new DateTimeOffset(first, TimeSpan.Zero))
                || (row.Outcome == (int)ScimPushResult.Unknown && !policy.ReplayUnknownOutcome)
                || (row.RetryAfter == DateTimeOffset.MaxValue.UtcTicks && policy.HonorRetryAfter),
            token => verify(feed, eventId, policy.Revision, token),
            cancellationToken);
    }

    /// <summary>
    /// Clears the receiver error of one open, unleased original after the verified repair evidence is recorded; push
    /// and poll share it and only the push budget differs.
    /// </summary>
    internal Task<bool> ResumeCoreAsync(
        ScimSetFeed feed,
        string eventId,
        Func<ScimSetDelivery, bool> refuses,
        Func<CancellationToken, Task<Guid?>> verify,
        CancellationToken cancellationToken
    )
    {
        var binding = EfScimSetStore<TContext>.FeedKey(feed, false);
        var key = ScimIdentityReservation.KeyFor(binding, feed.Issuer, eventId);

        return _owner.RunMutationAsync(
            feed.Scope,
            async (session, unitCancellationToken) =>
            {
                var row = await EfScimSetStore<TContext>
                    .LockedDeliveries(_db, item => item.Key == key && item.Feed == binding)
                    .SingleOrDefaultAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                if (row is null
                    || !row.ReceiverError
                    || row.Acknowledged is not null
                    || row.Ended is not null
                    || row.Lease is not null
                    || row.Id != eventId
                    || row.Content is null
                    || refuses(row))
                {
                    return false;
                }

                var proof = await verify(unitCancellationToken)
                    .ConfigureAwait(false);

                if (proof is not { } id
                    || id == Guid.Empty
                    || !await RecordEvidenceAsync(
                            session,
                            row,
                            "repair-" + row.Attempt.ToString(CultureInfo.InvariantCulture),
                            id,
                            unitCancellationToken)
                        .ConfigureAwait(false))
                {
                    return false;
                }

                row.ReceiverError = false;
                Approve(session, row);

                return true;
            },
            null,
            cancellationToken);
    }

    /// <summary>Applies a verified order proof to one undispatched event: closes its terminal gap or satisfies its
    /// dependencies.</summary>
    private async Task<bool> ApplyOrderProofInSessionAsync(
        ScimCreateSession session,
        ScimSetFeed feed,
        string eventId,
        string scope,
        string key,
        Func<ScimSetFeed, string, CancellationToken, Task<ScimPushOrderEvidence?>> verify,
        CancellationToken cancellationToken
    )
    {
        var row = await EfScimSetStore<TContext>
            .LockedDeliveries(_db, item => item.Key == key && item.Feed == scope)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (row is null
            || row.Id != eventId
            || row.Lease != null)
        {
            return false;
        }

        var proof = await verify(feed, eventId, cancellationToken)
            .ConfigureAwait(false);

        if (proof is null
            || proof.EvidenceId == Guid.Empty)
        {
            return false;
        }

        if (row.Ended is not null)
        {
            return proof.ReconciledTerminalGap
                && await RecordEvidenceAsync(session, row, ClosedGap, proof.EvidenceId, cancellationToken)
                    .ConfigureAwait(false);
        }

        return row.DispatchOrder is not null
            && await SatisfyDependenciesAsync(session, feed, scope, row, proof, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>Marks the row's unsatisfied dependencies named by the proof with its evidence.</summary>
    private async Task<bool> SatisfyDependenciesAsync(
        ScimCreateSession session,
        ScimSetFeed feed,
        string scope,
        ScimSetDelivery row,
        ScimPushOrderEvidence proof,
        CancellationToken cancellationToken
    )
    {
        var changed = false;
        var keys = EfScimSetStore<TContext>.RequiredKeys(scope, row.DependencyKey, feed.Issuer, proof.Satisfied);

        if (keys.Count == 0)
        {
            return false;
        }

        var edges = await _db
            .Set<ScimSetDependency>()
            .AsTracking()
            .Where(edge => edge.Dependent == row.DependencyKey && edge.Evidence == null && keys.Contains(edge.Required))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var edge in edges.Concat(
            _db
                .ChangeTracker
                .Entries<ScimSetDependency>()
                .Where(entry => entry.State == EntityState.Added
                    && entry.Entity.Dependent == row.DependencyKey
                    && keys.Contains(entry.Entity.Required))
                .Select(entry => entry.Entity)))
        {
            edge.Evidence = proof.EvidenceId.ToString("N");
            var entry = _db.Entry(edge);
            entry.DetectChanges();
            session.Approve(entry);
            changed = true;
        }

        return changed;
    }
}
