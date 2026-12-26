namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class EfScimSetStore<TContext> : IScimSetStore, IScimLifecycleAcceptanceStore
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly TContext _db;
    private readonly EfScimStore<TContext> _owner;

    public EfScimSetStore(
        TContext db,
        EfScimStore<TContext> owner,
        TimeProvider clock
    )
    {
        _db = db;
        _owner = owner;
        _clock = clock;
    }

    public async Task<string?> FindAcceptedAsync(
        ScimSetFeed feed,
        ScimApplicationEffect effect,
        CancellationToken cancellationToken
    )
    {
        if (effect.Tenant != feed.Scope.TenantId
            || effect.Source != feed.Scope.SourceId)
        {
            throw new InvalidOperationException("The application effect belongs to a different source.");
        }

        var signal = ScimIdentityReservation.KeyFor(FeedKey(feed, false), effect.Application, effect.Signal);

        return await FindReceiptAsync(signal, EffectFingerprint(effect), cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<string> AcceptAsync(
        ScimSetFeed feed,
        ScimApplicationEffect effect,
        ScimSetItem item,
        string contentDigest,
        CancellationToken cancellationToken
    )
    {
        if (effect.Tenant != feed.Scope.TenantId
            || effect.Source != feed.Scope.SourceId
            || effect.Sequence < 1
            || effect.Operation != item.Transaction
            || effect.SubjectUri != item.SubjectUri)
        {
            throw new InvalidOperationException(
                "The application effect is outside the authorized publication context.");
        }

        var scope = FeedKey(feed, false);
        var signal = ScimIdentityReservation.KeyFor(scope, effect.Application, effect.Signal);
        var stream = ScimIdentityReservation.KeyFor(
            ScimIdentityReservation.KeyFor(scope, effect.Application, effect.Link),
            "subject",
            effect.SubjectUri);

        var fingerprint = EffectFingerprint(effect);

        return _owner.RunReplayableMutationAsync(
            feed.Scope,
            async (session, unitCancellationToken) =>
            {
                var accepted = await FindReceiptAsync(signal, fingerprint, unitCancellationToken)
                    .ConfigureAwait(false);

                if (accepted is not null)
                {
                    return accepted;
                }

                var last = await _db
                    .Set<ScimLifecycleReceipt>()
                    .Where(row => row.Stream == stream)
                    .MaxAsync(row => (long?)row.Sequence, unitCancellationToken)
                    .ConfigureAwait(false);

                if (effect.Sequence - 1 != (last ?? 0L))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The confirmed transition is outside the next application sequence.");
                }

                await StageItemAsync(feed, false, item, contentDigest, session, unitCancellationToken)
                    .ConfigureAwait(false);

                session.Approve(
                    _db.Add(
                        new ScimLifecycleReceipt
                        {
                            Key = signal,
                            Stream = stream,
                            Sequence = effect.Sequence,
                            Fingerprint = fingerprint,
                            Jti = item.Id,
                        }));

                return item.Id;
            },
            cancellationToken);
    }

    public async Task StageAsync(
        ScimSetFeed feed,
        bool incoming,
        ScimSetItem item,
        string contentDigest,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(item.Id);
        ArgumentOutOfRangeException.ThrowIfZero(item.ProtectedToken.Length);
        if (contentDigest.Length != 64
            || contentDigest.Any(c => !char.IsAsciiHexDigit(c)))
        {
            throw new ArgumentException("Expected SHA-256.", nameof(contentDigest));
        }

        // WHY: Inside the serializable unit, a read that finds no row covers the place of other new items too. A
        // second publisher would then wait for the first or fail because of it. The read therefore comes before the
        // unit, and the primary key decides between two publishers of the same item.
        _owner.RequireCleanUnit();
        if (await IsStagedAsync(feed, incoming, item, contentDigest, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await _owner
                .RunReplayableMutationAsync(
                    feed.Scope,
                    async (session, unitCancellationToken) =>
                    {
                        await AddItemAsync(feed, incoming, item, contentDigest, session, unitCancellationToken)
                            .ConfigureAwait(false);

                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is DbUpdateException or ScimProtocolException)
        {
            // WHY: Another publisher may have committed the same item since the read. Its row makes this call a
            // repetition; without the row the original failure stands.
            if (!await IsStagedAsync(feed, incoming, item, contentDigest, cancellationToken)
                .ConfigureAwait(false))
            {
                throw;
            }
        }
    }

    public async Task<ScimSetPage> DeliverAsync(
        ScimSetFeed feed,
        int maximum,
        int maximumBytes,
        CancellationToken cancellationToken
    )
    {
        var page = await ClaimPageAsync(feed, maximum, maximumBytes, static item => item, cancellationToken)
            .ConfigureAwait(false);

        return new ScimSetPage(page.Items, page.MoreAvailable);
    }

    public async Task<ScimSetPollPage> PollAsync(
        ScimSetFeed feed,
        ScimSetPoll request,
        int maximum,
        int maximumBytes,
        Func<ScimSetItem, string?> open,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Acknowledged.IsEmpty
            || !request.Errors.IsEmpty)
        {
            await ConfirmCoreAsync(feed, request, cancellationToken)
                .ConfigureAwait(false);
        }

        var page = await ClaimPageAsync(
                feed,
                maximum,
                maximumBytes,
                item => open(item) is { } compact
                    ? new Opened(item.Id, compact)
                    : null,
                cancellationToken)
            .ConfigureAwait(false);

        return new ScimSetPollPage(
            page.Items.ToDictionary(item => item.Id, item => item.Compact, StringComparer.Ordinal),
            page.MoreAvailable);
    }

    public Task ConfirmAsync(
        ScimSetFeed feed,
        ScimSetPoll poll,
        CancellationToken cancellationToken
    ) => ConfirmCoreAsync(feed, poll, cancellationToken);

    public async Task<ScimSetItem?> RecoverAsync(
        ScimSetFeed feed,
        bool incoming,
        string id,
        TimeSpan recoveryWindow,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(recoveryWindow, TimeSpan.Zero);
        var scope = FeedKey(feed, incoming);
        var key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, id);
        var cutoff = (_clock.GetUtcNow() - recoveryWindow).UtcTicks;
        var row = await _db
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                row => row.Key == key
                    && row.Content != null
                    && (incoming
                        ? row.Releasable == null || row.Releasable > cutoff
                        : row.Acknowledged == null || row.Acknowledged > cutoff),
                cancellationToken)
            .ConfigureAwait(false);

        return row is { Content: { } content } && row.Feed == scope && row.Id == id
            ? new ScimSetItem(id, content)
            : null;
    }

    public async Task<IReadOnlyList<ScimPublicationBlock>> BlocksAsync(
        ScimSetFeed feed,
        int maximum,
        ScimPublicationBlock? after,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        var scope = FeedKey(feed, false);
        var query = _db
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .Where(row => row.Feed == scope && row.Reason != null);

        if (after is not null)
        {
            var ticks = after.Occurred.UtcTicks;
            var key = ScimIdentityReservation.KeyFor(scope, "blocked", after.Transaction);
            query = query.Where(row => row.Created > ticks || (row.Created == ticks && row.Key.CompareTo(key) > 0));
        }

        var rows = await query
            .OrderBy(row => row.Created)
            .ThenBy(row => row.Key)
            .Take(maximum)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Select(Block)
            .ToArray();
    }

    public Task<bool> ReleaseBlockAsync(
        ScimSetFeed feed,
        ScimPublicationBlock block,
        ScimPreparedPublication replacement,
        CancellationToken cancellationToken
    )
    {
        var scope = FeedKey(feed, false);
        if (FeedKey(replacement.Feed, false) != scope
            || replacement.Jti is null
            || replacement.ProtectedToken is not { Length: > 0 }
            || replacement.Digest is not { Length: 64 } digest
            || replacement.BlockReason is not null)
        {
            throw new InvalidOperationException("The historical contract correction is invalid.");
        }

        var key = ScimIdentityReservation.KeyFor(scope, "blocked", block.Transaction);

        return _owner.RunMutationAsync(
            feed.Scope,
            async (session, unitCancellationToken) =>
            {
                var row = await LockedDeliveries(_db, row => row.Key == key)
                    .SingleOrDefaultAsync(unitCancellationToken)
                    .ConfigureAwait(false);

                if (row is not { Reason: not null }
                    || row.ResourceType != block.ResourceType
                    || row.Transaction != block.Transaction
                    || row.Method != block.Method
                    || row.Created != block.Occurred.UtcTicks
                    || row.Agreement != block.Agreement
                    || row.SubjectUri != block.SubjectUri
                    || row.Revision != block.Revision
                    || row.Subject != block.Subject)
                {
                    return false;
                }

                var target = new ScimSetDelivery
                {
                    Key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, replacement.Jti),
                    Feed = scope,
                    DisclosureKey = DisclosureKey(replacement.Feed),
                    Id = replacement.Jti,
                    Digest = digest,
                    Content = replacement.ProtectedToken,
                    Created = row.Created,
                    Transaction = row.Transaction,
                    DispatchOrder = row.DispatchOrder,
                    Stage = row.Stage,
                    TraceParent = row.TraceParent,
                    DependencyKey = row.DependencyKey,
                    CreationProof = row.CreationProof,
                    Revision = row.Revision,
                    Subject = row.Subject,
                    SubjectUri = row.SubjectUri,
                    ResourceType = row.ResourceType,
                    Method = row.Method,
                    Agreement = replacement.Agreement,
                    Paths = JsonSerializer.Serialize(replacement.NoticePaths),
                    TransportSize = Cost(
                        replacement.Jti,
                        replacement.CompactLength ?? replacement.ProtectedToken.Length),
                };

                session.Approve(_db.Remove(row));
                session.Approve(_db.Add(target));
                if (row.Method == ScimHttpMethods.Delete)
                {
                    await LockSubjectAsync(_db, session, scope, row.SubjectUri, true, unitCancellationToken)
                        .ConfigureAwait(false);
                }

                return true;
            },
            null,
            cancellationToken);
    }

    public Task<int> PurgeAsync(
        TimeSpan recoveryWindow,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(recoveryWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        var cutoff = (_clock.GetUtcNow() - recoveryWindow).UtcTicks;
        var rows = _db.Set<ScimSetDelivery>();
        var candidates = DueOriginals(rows, cutoff)
            .OrderBy(row => row.Acknowledged)
            .ThenBy(row => row.Key)
            .Take(maximum)
            .Select(row => row.Key);

        return ScimCleanup.RunAsync(
            _db,
            statementCancellationToken => rows
                .Where(row => candidates.Contains(row.Key) && row.Acknowledged <= cutoff)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.Content, (byte[]?)null),
                    statementCancellationToken),
            cancellationToken);
    }

    /// <summary>Selects the acknowledged originals whose recovery window ended at the cutoff.</summary>
    internal static IQueryable<ScimSetDelivery> DueOriginals(
        IQueryable<ScimSetDelivery> rows,
        long cutoff
    ) => rows.Where(row => row.Acknowledged <= cutoff && row.Content != null);

    /// <summary>
    ///     Returns the delivery rows a unit reads before it changes them, as a tracked exclusive locking read.
    /// </summary>
    /// <remarks>
    /// Leasing, resolving, resuming, ending, processing and confirming an item each decide on the state of its row and
    /// then write it. The lock makes a concurrent unit on the same row wait until this one commits and then decide on
    /// the committed state, so neither writes over a change it has not seen.
    /// </remarks>
    internal static IQueryable<ScimSetDelivery> LockedDeliveries(
        TContext db,
        Expression<Func<ScimSetDelivery, bool>> rows
    ) => ScimRowLocking.Exclusive(
        db,
        db
            .Set<ScimSetDelivery>()
            .AsTracking()
            .Where(rows));

    internal static string FeedKey(
        ScimSetFeed feed,
        bool incoming
    )
    {
        var scope = ScimIdentityReservation.KeyFor(feed.Scope.TenantId, feed.Scope.SourceId, feed.FeedId);
        var recipient = ScimIdentityReservation.KeyFor(feed.Incarnation, feed.ReceiverId, feed.Audience);

        return ScimIdentityReservation.KeyFor(
            scope,
            recipient,
            incoming
                ? "in:" + feed.Issuer
                : "out:" + feed.Issuer);
    }

    // WHY: A blocked publication row stores the complete obligation whenever it stores its reason.
    private static ScimPublicationBlock Block(
        ScimSetDelivery row
    ) => new(
        row.Transaction ?? throw PartialBlock(),
        row.ResourceType ?? throw PartialBlock(),
        row.Subject ?? throw PartialBlock(),
        row.SubjectUri ?? throw PartialBlock(),
        row.Method ?? throw PartialBlock(),
        row.Revision ?? throw PartialBlock(),
        new DateTimeOffset(row.Created, TimeSpan.Zero),
        row.Reason ?? throw PartialBlock(),
        row.Agreement ?? throw PartialBlock(),
        ScimJsonValues.Required<string[]>(row.Paths ?? throw PartialBlock()));

    private static InvalidOperationException PartialBlock()
        => new("A blocked publication row lacks part of its obligation.");

    private sealed record PageCandidate(
        string Key,
        long Order,
        int Bytes
    );

    private sealed record Opened(
        string Id,
        string Compact
    );
}
