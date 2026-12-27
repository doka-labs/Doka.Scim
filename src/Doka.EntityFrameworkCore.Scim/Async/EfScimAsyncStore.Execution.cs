namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class EfScimAsyncStore<TContext>
{
    public async Task ExecuteAsync(
        ScimAsyncIntent intent,
        Func<ScimResourceSnapshot?, CancellationToken, Task<ScimAsyncTerminal>> protectCompletion,
        Func<CancellationToken, Task> mutate,
        CancellationToken cancellationToken
    )
    {
        var session = _context.GetService<ScimCreateSession>();
        if (session.AsyncExecution is not null)
        {
            throw new InvalidOperationException("An asynchronous request is already active.");
        }

        session.AsyncExecution = CreateExecution(intent, protectCompletion, session);
        try
        {
            await mutate(cancellationToken)
                .ConfigureAwait(false);

            if (!session.AsyncExecution.Committed)
            {
                throw new InvalidOperationException("The resource writer did not commit the asynchronous result.");
            }
        }
        finally
        {
            session.AsyncExecution = null;
        }
    }

    public async Task<bool> FailAsync(
        ScimAsyncAttempt attempt,
        ScimAsyncTerminal protectedCompletion,
        IReadOnlyList<string> passed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var intent = attempt.Intent;
        try
        {
            return await _writer
                .RunMutationAsync(
                    intent.Scope,
                    async (session, unitCancellationToken) =>
                    {
                        // WHY: Only the attempt that owns the current state may end the operation with a failure. The
                        // lock keeps another worker from claiming it between this check and the commit.
                        var current = await ScimRowLocking
                            .Exclusive(_context, Unchanged(attempt))
                            .AsNoTracking()
                            .Select(row => row.Revision)
                            .ToListAsync(unitCancellationToken)
                            .ConfigureAwait(false);

                        if (current.Count == 0)
                        {
                            return false;
                        }

                        var row = await RequirePendingAsync(intent, unitCancellationToken)
                            .ConfigureAwait(false);

                        if (!await ArePendingAsync(passed, unitCancellationToken)
                            .ConfigureAwait(false))
                        {
                            return false;
                        }

                        row.Failed = true;
                        Complete(
                            row,
                            protectedCompletion,
                            _clock.GetUtcNow()
                                .UtcTicks,
                            session);

                        return true;
                    },
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (EfScimStore<TContext>.RolledBackInventoryConflict)
        {
            // WHY: The engine ends one of two transactions that change this operation or decide on each other's part.
            // The failure rests on a state that may be gone, so the operation stays pending for a later attempt.
            return false;
        }
    }

    /// <summary>Tells inside the current transaction whether every given operation is still pending.</summary>
    private async Task<bool> ArePendingAsync(
        IReadOnlyList<string> transactions,
        CancellationToken cancellationToken
    )
    {
        if (transactions.Count == 0)
        {
            return true;
        }

        var revisions = await ScimRowLocking
            .Shared(
                _context,
                _context
                    .Set<ScimAsyncOperation>()
                    .Where(row => transactions.Contains(row.TransactionId)))
            .AsNoTracking()
            .Select(row => row.Revision)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return revisions.Count == transactions.Count && revisions.All(revision => revision == 0);
    }

    private void Stage(
        ScimAsyncIntent intent,
        ScimCreateSession session
    )
    {
        if (intent.ProtectedSensitiveBody is not null
            && intent.SensitiveBodyExpires is null)
        {
            throw new ArgumentException("Protected sensitive input requires an expiry.", nameof(intent));
        }

        if ((intent.BatchSlot is null && !Guid.TryParseExact(intent.TransactionId, "N", out _))
            || string.IsNullOrWhiteSpace(intent.SubjectId)
            || intent.ProtectedRequest.Length == 0
            || intent.Method is not (ScimHttpMethods.Post
                or ScimHttpMethods.Put
                or ScimHttpMethods.Patch
                or ScimHttpMethods.Delete))
        {
            throw new ArgumentException("Expected a complete asynchronous mutation.", nameof(intent));
        }

        if (intent.Method == ScimHttpMethods.Post)
        {
            _writer.IdAllocator.Validate(
                intent.Scope.TenantId,
                intent.Scope.SourceId,
                intent.ResourceType,
                intent.SubjectId);

            ScimIdentityReservation.Stage(_context, intent.Scope.TenantId, intent.Scope.SourceId, intent.SubjectId);
        }

        session.Approve(
            _context.Add(
                new ScimAsyncOperation
                {
                    TransactionId = intent.TransactionId,
                    TraceParent = ScimTelemetry.CurrentTraceParent(),
                    Actor = intent.Scope.ActorId,
                    Tenant = intent.Scope.TenantId,
                    Source = intent.Scope.SourceId,
                    ResourceType = intent.ResourceType,
                    CollectionKey = intent.CollectionKey,
                    SubjectId = intent.SubjectId,
                    Method = intent.Method,

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    Request = intent.ProtectedRequest.ToArray(),
                    Accepted = _clock.GetUtcNow()
                        .UtcTicks,
                    SensitiveBody = intent.ProtectedSensitiveBody?.ToArray(),
                    SensitiveDeadline = intent.SensitiveBodyExpires?.UtcTicks,
                    DirectoryUri = intent.BatchSlot?.DirectoryUri,
                    Directory = intent.BatchSlot?.Directory,
                    OriginalIndex = intent.BatchSlot?.OriginalIndex,
                    ExecutionOrder = intent.BatchSlot?.ExecutionOrder,
                }));
    }

    private async Task<ScimAsyncRecord?> FindAsync(
        string transactionId,
        ScimProvisioningScope scope,
        bool includeInput,
        CancellationToken cancellationToken
    )
    {
        var row = await ReadableOperations(includeInput)
            .SingleOrDefaultAsync(
                row => row.TransactionId == transactionId
                    && row.Tenant == scope.TenantId
                    && row.Source == scope.SourceId
                    && row.Actor == scope.ActorId,
                cancellationToken)
            .ConfigureAwait(false);

        return row is not null && Matches(row, transactionId, scope)
            ? Record(row)
            : null;
    }

    private ScimAsyncExecution CreateExecution(
        ScimAsyncIntent intent,
        Func<ScimResourceSnapshot?, CancellationToken, Task<ScimAsyncTerminal>> protectCompletion,
        ScimCreateSession session
    )
    {
        var started = _clock.GetUtcNow()
            .UtcTicks;

        return new ScimAsyncExecution(
            intent,

            // WHY: The execution contract hands in the caller's scope so that this guard can reject a foreign
            // context; the admitted intent carries everything else.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
            async (scope, unitCancellationToken) =>
            {
                if (scope.ActorId != intent.Scope.ActorId
                    || scope.TenantId != intent.Scope.TenantId
                    || scope.SourceId != intent.Scope.SourceId)
                {
                    throw new InvalidOperationException("Asynchronous execution context mismatch.");
                }

                return await RequirePendingAsync(intent, unitCancellationToken)
                    .ConfigureAwait(false);
            },
            async (row, snapshot, type, unitCancellationToken) =>
            {
                if (row.SensitiveDeadline
                    <= _clock.GetUtcNow()
                        .UtcTicks)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The protected input has expired.");
                }

                var terminal = await protectCompletion(snapshot, unitCancellationToken)
                    .ConfigureAwait(false);

                if (terminal.CollectionKey != ScimScopedKey.ForCollection(type))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The original asynchronous collection binding has changed.");
                }

                Complete(row, terminal, started, session);
            });
    }

    private async Task<ScimAsyncOperation> RequirePendingAsync(
        ScimAsyncIntent intent,
        CancellationToken cancellationToken
    )
    {
        var row = await _context
            .Set<ScimAsyncOperation>()
            .AsTracking()
            .SingleOrDefaultAsync(
                row => row.TransactionId == intent.TransactionId && row.Revision == 0,
                cancellationToken)
            .ConfigureAwait(false);

        if (row is null
            || !Matches(row, intent.TransactionId, intent.Scope)
            || row.Method != intent.Method
            || row.SubjectId != intent.SubjectId
            || row.ResourceType != intent.ResourceType
            || row.CollectionKey != intent.CollectionKey
            || row.Request is null
            || !row
                .Request
                .AsSpan()
                .SequenceEqual(intent.ProtectedRequest))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The asynchronous operation is no longer available for execution.");
        }

        return row;
    }

    private void Complete(
        ScimAsyncOperation row,
        ScimAsyncTerminal result,
        long started,
        ScimCreateSession session
    )
    {
        ArgumentOutOfRangeException.ThrowIfZero(result.ProtectedResult.Length);
        if (row.CollectionKey != result.CollectionKey)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "The original asynchronous collection binding has changed.");
        }

        if (result.Publication is { } publication)
        {
            if (publication is not { Jti: { } jti, ProtectedToken: { } token, Digest: { } digest })
            {
                throw new InvalidOperationException("An asynchronous completion publishes a sealed original.");
            }

            if (publication.Feed.Scope.TenantId != row.Tenant
                || publication.Feed.Scope.SourceId != row.Source)
            {
                throw new InvalidOperationException(
                    "The completion feed and original request belong to different inventories.");
            }

            var key = EfScimSetStore<TContext>.FeedKey(publication.Feed, false);
            var delivery = new ScimSetDelivery
            {
                Key = ScimIdentityReservation.KeyFor(key, publication.Feed.Issuer, jti),
                Feed = key,
                Id = jti,
                Digest = digest,
                Content = token,
                Created = _clock.GetUtcNow()
                    .UtcTicks,
                Transaction = row.TransactionId,
                Subject = row.SubjectId,
                Method = row.Method,
                ResourceType = row.ResourceType,
                Revision = result.ResourceRevision,
                Agreement = publication.Agreement,
                TransportSize = EfScimSetStore<TContext>.Cost(
                    publication.Jti,
                    publication.CompactLength ?? token.Length),
            };

            EfScimSetStore<TContext>.StageOutgoing(
                _context,
                session,
                delivery,
                publication.Feed,
                publication.Prerequisites,
                publication.CreatedResource);
        }

        row.Result = result.ProtectedResult;
        row.Status = result.Status;
        row.ResourceRevision = result.ResourceRevision;
        row.Reason = result.ReasonCode;
        row.Started = started;
        row.Request = null;
        row.SensitiveBody = null;
        row.Completed = _clock.GetUtcNow()
            .UtcTicks;

        row.Revision = 1;
        _context.ChangeTracker.DetectChanges();
        session.Approve(_context.Entry(row));
    }

    private static bool Matches(
        ScimAsyncOperation row,
        string txn,
        ScimProvisioningScope scope
    ) => row.TransactionId == txn
        && row.Tenant == scope.TenantId
        && row.Source == scope.SourceId
        && row.Actor == scope.ActorId;
}
