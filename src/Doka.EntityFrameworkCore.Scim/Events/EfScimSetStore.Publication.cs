namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimSetStore<TContext>
{
    internal static async Task StagePublicationAsync(
        TContext db,
        ScimCreateSession session,
        ScimPublicationChange change,
        ScimPreparedPublication publication,
        IReadOnlyList<ScimMembershipEdgeChange> memberships,
        CancellationToken cancellationToken
    )
    {
        if (publication.Feed.Scope.TenantId != change.Scope.TenantId
            || publication.Feed.Scope.SourceId != change.Scope.SourceId)
        {
            throw new InvalidOperationException("The selected feed belongs to another inventory.");
        }

        var feed = FeedKey(publication.Feed, false);
        var pending = publication.BlockReason is null;
        if ((pending
                && (string.IsNullOrEmpty(publication.Jti)
                    || publication.ProtectedToken is not { Length: > 0 }
                    || publication.Digest?.Length != 64))
            || (!pending && (publication.ProtectedToken is not null || publication.Jti is not null)))
        {
            throw new InvalidOperationException(
                "The publication does not identify a deliverable original or a blocked obligation.");
        }

        if (publication.LifecycleEffect is { } effect)
        {
            var stream = ScimIdentityReservation.KeyFor(
                feed,
                "shared-effect",
                ScimIdentityReservation.KeyFor(publication.Agreement, change.Type.Name, change.Id));

            var signal = ScimIdentityReservation.KeyFor(stream, "revision", effect.Key);
            var fingerprint = ScimIdentityReservation.KeyFor(
                stream,
                effect.Key,
                effect.Value
                    ? "active"
                    : "inactive");

            var prior = db
                    .Set<ScimLifecycleReceipt>()
                    .Local
                    .FirstOrDefault(row => row.Key == signal)
                ?? await db
                    .Set<ScimLifecycleReceipt>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(row => row.Key == signal, cancellationToken)
                    .ConfigureAwait(false);

            if (prior is not null)
            {
                if (prior.Fingerprint != fingerprint)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The confirmed effect revision was reused.");
                }

                return;
            }

            session.Approve(
                db.Add(
                    new ScimLifecycleReceipt
                    {
                        Key = signal,
                        Stream = stream,
                        Sequence = change.Revision,
                        Fingerprint = fingerprint,
                        Jti = publication.Jti
                            ?? throw new InvalidOperationException("Missing lifecycle SET identifier."),
                    }));
        }

        var row = PublicationRow(change, publication, feed, pending);
        if (publication.BlockReason is { } reason)
        {
            session.CommitNotices.Add(()
                => ScimPublicationBlockLog.Blocked(db, publication.Feed.FeedId, change.Transaction, reason));
        }

        var required = RequiredResources(change, publication, memberships);
        if (pending && change.Method == ScimHttpMethods.Delete)
        {
            await LockSubjectAsync(db, session, feed, row.SubjectUri, true, cancellationToken)
                .ConfigureAwait(false);
        }

        StageOutgoing(db, session, row, publication.Feed, required, publication.CreatedResource);
    }

    /// <summary>
    ///     Locks the deletion row of the subject on the feed before the publication takes its place in the feed, so a
    ///     delete event and a feed removal of one subject commit one after the other. Records a delete event, and
    ///     refuses a feed removal of a subject whose deletion the feed announced.
    /// </summary>
    /// <remarks>
    ///     Two units that find no row both insert it; the engine ends one of them before its commit, so the feed never
    ///     holds a removal that was decided without a delete committed ahead of it.
    /// </remarks>
    internal static async Task LockSubjectAsync(
        TContext db,
        ScimCreateSession session,
        string feed,
        string? subjectUri,
        bool deleting,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(subjectUri);
        var key = DeletionKey(feed, subjectUri);
        var row = db
                .Set<ScimSetDeletion>()
                .Local
                .FirstOrDefault(item => item.Key == key)
            ?? await ScimRowLocking
                .Exclusive(
                    db,
                    db
                        .Set<ScimSetDeletion>()
                        .AsTracking()
                        .Where(item => item.Key == key))
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

        if (row is null)
        {
            session.Approve(
                db.Add(
                    new ScimSetDeletion
                    {
                        Key = key,
                        Deleted = deleting,
                    }));

            return;
        }

        if (!deleting
            && row.Deleted)
        {
            // WHY: RFC 9967 section 2.4.4 forbids a feed removal for a resource whose deletion the feed announced.
            // https://www.rfc-editor.org/rfc/rfc9967#section-2.4.4
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The feed already announced the deletion of this resource.");
        }

        if (deleting && !row.Deleted)
        {
            row.Deleted = true;
            session.Approve(db.Entry(row));
        }
    }

    private static string DeletionKey(
        string feed,
        string subjectUri
    ) => ScimIdentityReservation.KeyFor(feed, "deleted-subject", subjectUri);

    /// <summary>Stages the item inside a unit that decides on further rows, unless it is staged already.</summary>
    private async Task StageItemAsync(
        ScimSetFeed feed,
        bool incoming,
        ScimSetItem item,
        string contentDigest,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        if (!await IsStagedAsync(feed, incoming, item, contentDigest, cancellationToken)
            .ConfigureAwait(false))
        {
            await AddItemAsync(feed, incoming, item, contentDigest, session, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Reports whether the store holds the item, and refuses its identifier for another event.</summary>
    private async Task<bool> IsStagedAsync(
        ScimSetFeed feed,
        bool incoming,
        ScimSetItem item,
        string contentDigest,
        CancellationToken cancellationToken
    )
    {
        var scope = FeedKey(feed, incoming);
        var key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, item.Id);
        var prior = await _db
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .Where(row => row.Key == key)
            .Select(row => new
            {
                row.Feed,
                row.Id,
                row.Digest,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (prior is null)
        {
            return false;
        }

        if (prior.Feed != scope
            || prior.Id != item.Id
            || prior.Digest != contentDigest)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                null,
                "The token identifier is bound to another event.");
        }

        return true;
    }

    private async Task AddItemAsync(
        ScimSetFeed feed,
        bool incoming,
        ScimSetItem item,
        string contentDigest,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var scope = FeedKey(feed, incoming);
        var row = new ScimSetDelivery
        {
            Key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, item.Id),
            Feed = scope,
            Id = item.Id,
            Digest = contentDigest,
            Created = _clock.GetUtcNow()
                .UtcTicks,
            Content = item.ProtectedToken,
            Transaction = item.Transaction,
            SubjectUri = item.SubjectUri,
            TransportSize = Cost(item.Id, item.CompactLength ?? item.ProtectedToken.Length),
        };

        if (incoming)
        {
            row.DisclosureKey = DisclosureKey(feed);
            session.Approve(_db.Add(row));

            return;
        }

        if (item.RemovesFromFeed
            || item.AnnouncesDeletion)
        {
            await LockSubjectAsync(_db, session, scope, item.SubjectUri, item.AnnouncesDeletion, cancellationToken)
                .ConfigureAwait(false);
        }

        StageOutgoing(_db, session, row, feed, item.Prerequisites, item.CreatedResource);
    }

    private static string EffectFingerprint(
        ScimApplicationEffect effect
    ) => Convert.ToHexString(
        SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(effect with { Occurred = effect.Occurred.ToUniversalTime() })));

    private async Task<string?> FindReceiptAsync(
        string signal,
        string fingerprint,
        CancellationToken cancellationToken
    )
    {
        var prior = await _db
            .Set<ScimLifecycleReceipt>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Key == signal, cancellationToken)
            .ConfigureAwait(false);

        if (prior is null)
        {
            return null;
        }

        if (prior.Fingerprint != fingerprint)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The committed effect identity was reused.");
        }

        return prior.Jti;
    }

    private static ScimSetDelivery PublicationRow(
        ScimPublicationChange change,
        ScimPreparedPublication publication,
        string feed,
        bool pending
    ) => new()
    {
        Key = pending && publication.Jti is { } jti
            ? ScimIdentityReservation.KeyFor(feed, publication.Feed.Issuer, jti)
            : ScimIdentityReservation.KeyFor(feed, "blocked", change.Transaction),
        Feed = feed,
        Id = publication.Jti ?? change.Transaction,
        Digest = publication.Digest ?? string.Empty,
        Content = publication.ProtectedToken,
        Created = change.Occurred.UtcTicks,
        Transaction = change.Transaction,
        ResourceType = change.Type.Name,
        SubjectUri = "/" + change.Type.Endpoint.Trim('/') + "/" + Uri.EscapeDataString(change.Id),
        Revision = change.Revision,
        Subject = change.Id,
        Method = change.Method,
        Reason = publication.BlockReason,
        Agreement = publication.Agreement,
        Paths = JsonSerializer.Serialize(publication.NoticePaths),
        TransportSize = Cost(publication.Jti, publication.CompactLength ?? publication.ProtectedToken?.Length ?? 0),
    };

    /// <summary>Adds the members a published group change adds, except the resource it created, as
    /// prerequisites.</summary>
    private static ScimPushPrerequisites RequiredResources(
        ScimPublicationChange change,
        ScimPreparedPublication publication,
        IReadOnlyList<ScimMembershipEdgeChange> memberships
    )
    {
        var required = publication.Prerequisites;
        if (change.Type.BaseSchema.Id == ScimIdentitySchemas.Group.Id)
        {
            required = required with
            {
                Resources = required
                    .Resources
                    .Concat(
                        memberships
                            .Where(edge => edge.Added
                                && edge.Membership.GroupId == change.Id
                                && edge.Membership.SubjectId != publication.CreatedResource)
                            .Select(edge => edge.Membership.SubjectId))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
            };
        }

        return required;
    }

    internal static void StageOutgoing(
        TContext db,
        ScimCreateSession session,
        ScimSetDelivery row,
        ScimSetFeed feed,
        ScimPushPrerequisites prerequisites,
        string? createdResource
    )
    {
        // WHY: The feed order is assigned once the publication has committed (SequenceAsync), so a publisher never
        // waits for or fails because of another publisher of the feed. Publications can share their creation time,
        // with a coarse or a fixed host clock, so the stage orders them: it rises with every publication of the
        // process, which keeps the order within a unit and puts a unit that starts after another one behind it.
        row.Stage = ScimPublicationStage.Next();

        row.DisclosureKey = DisclosureKey(feed);
        row.TraceParent = ScimTelemetry.CurrentTraceParent();
        SetPrerequisites(db, session, row, feed, prerequisites, createdResource);
        session.Approve(db.Add(row));
    }

    internal static void SetPrerequisites(
        TContext db,
        ScimCreateSession session,
        ScimSetDelivery row,
        ScimSetFeed feed,
        ScimPushPrerequisites prerequisites,
        string? createdResource
    )
    {
        row.DependencyKey = row.Key;
        if (createdResource is not null)
        {
            ArgumentException.ThrowIfNullOrEmpty(createdResource);
            row.CreationProof = ProofKey(row.Feed, "created-resource", createdResource);
        }

        foreach (var required in RequiredKeys(row.Feed, row.Key, feed.Issuer, prerequisites))
        {
            session.Approve(
                db.Add(
                    new ScimSetDependency
                    {
                        Dependent = row.Key,
                        Required = required,
                    }));
        }
    }

    internal static HashSet<string> RequiredKeys(
        string scope,
        string? dependent,
        string issuer,
        ScimPushPrerequisites prerequisites
    )
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in prerequisites.Events)
        {
            ArgumentException.ThrowIfNullOrEmpty(id);
            keys.Add(ScimIdentityReservation.KeyFor(scope, issuer, id));
        }

        foreach (var id in prerequisites.Resources)
        {
            ArgumentException.ThrowIfNullOrEmpty(id);
            keys.Add(ProofKey(scope, "created-resource", id));
        }

        if (prerequisites.RequiresReview)
        {
            // WHY: Only a row with declared prerequisites has a dependency key; a review proof for another row keeps
            // the argument failure it always raised.
            keys.Add(ProofKey(scope, "review", dependent ?? throw new ArgumentNullException(nameof(dependent))));
        }

        return keys;
    }

    private static string ProofKey(
        string feed,
        string kind,
        string id
    ) => ScimIdentityReservation.KeyFor(ScimIdentityReservation.KeyFor(feed, "push-dependency", kind), kind, id);

    internal static int Cost(
        string? id,
        int compactLength
    ) => checked(compactLength
        + JsonSerializer.SerializeToUtf8Bytes(id)
            .Length
        + 4);
}
