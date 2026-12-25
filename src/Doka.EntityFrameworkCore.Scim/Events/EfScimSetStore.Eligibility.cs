namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimSetStore<TContext>
{
    /// <summary>
    /// Selects the numbered, open items of an outgoing feed that push and poll may hand out: every prerequisite is
    /// satisfied and no earlier open item of the same subject, or of the whole feed when it is serialized, waits.
    /// </summary>
    /// <remarks>
    /// An earlier item waits while it is unacknowledged, also as a blocked publication without content or after a
    /// receiver error; an ended item waits until an order proof closes its gap.
    /// </remarks>
    internal static IQueryable<ScimSetDelivery> Eligible(
        TContext db,
        string feed,
        bool serialize
    ) => Eligible(db, feed, serialize, null, []);

    /// <summary>
    /// Selects the eligible items for one receiver view: an earlier item of another disclosure revision or one the
    /// receiver cannot open is not part of that receiver's sequence and holds nothing back.
    /// </summary>
    /// <remarks>
    /// The same holds for a prerequisite: a required item that exists only outside the receiver's sequence can
    /// never be acknowledged by that receiver, so it does not hold the dependent item. A required item that the
    /// receiver can see, or that is not published yet, still holds it until it is acknowledged.
    /// </remarks>
    internal static IQueryable<ScimSetDelivery> Eligible(
        TContext db,
        string feed,
        bool serialize,
        string? disclosure,
        IReadOnlyCollection<string> unseen
    )
    {
        var all = db.Set<ScimSetDelivery>();
        var missing = db
            .Set<ScimSetDependency>()
            .Where(edge => edge.Evidence == null
                && !all.Any(receipt => receipt.Feed == feed
                    && receipt.Acknowledged != null
                    && receipt.Ended == null
                    && (receipt.Key == edge.Required || receipt.CreationProof == edge.Required))
                && (disclosure == null
                    || !all.Any(required => required.Feed == feed
                        && (required.Key == edge.Required || required.CreationProof == edge.Required))
                    || all.Any(required => required.Feed == feed
                        && (required.Key == edge.Required || required.CreationProof == edge.Required)
                        && required.DisclosureKey == disclosure
                        && !unseen.Contains(required.Key))));

        return all.Where(row => row.Feed == feed
            && row.Acknowledged == null
            && row.Ended == null
            && row.DispatchOrder != null
            && !missing.Any(edge => edge.Dependent == row.DependencyKey)
            && !all.Any(prior => prior.Feed == feed
                && prior.Key != row.Key
                && prior.Acknowledged == null
                && (disclosure == null || prior.DisclosureKey == disclosure)
                && !unseen.Contains(prior.Key)
                && (prior.Ended == null
                    || !db
                        .Set<ScimSetDependency>()
                        .Any(evidence => evidence.Dependent == (prior.DependencyKey ?? prior.Key)
                            && evidence.Required == EfScimPushStore<TContext>.ClosedGap
                            && evidence.Evidence != null))
                && (serialize
                    || row.SubjectUri == null
                    || prior.SubjectUri == null
                    || prior.SubjectUri == row.SubjectUri)
                && prior.DispatchOrder < row.DispatchOrder));
    }

    /// <summary>Numbers the committed items of the feed, one unit of its own per batch.</summary>
    /// <remarks>
    /// The numbering reads the feed, so it runs before the unit that reads the feed order; that unit then still takes
    /// its locks before its first ordinary read. The numbering only fills missing orders, so a run that loses a
    /// serialization conflict to a concurrent change of an item runs again.
    /// </remarks>
    internal static async Task SequenceFeedAsync(
        EfScimStore<TContext> owner,
        TContext db,
        ScimSetFeed feed,
        string binding,
        CancellationToken cancellationToken
    )
    {
        while (await owner
            .RunReplayableMutationAsync(
                feed.Scope,
                (_, unitCancellationToken) => SequenceAsync(db, binding, SequenceBatch, unitCancellationToken),
                cancellationToken)
            .ConfigureAwait(false))
        {
            // WHY: Each run numbers the next batch and reports whether another one may follow.
        }
    }
}
