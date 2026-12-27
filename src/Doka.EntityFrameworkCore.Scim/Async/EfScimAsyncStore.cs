namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class EfScimAsyncStore<TContext> : IScimAsyncStore, IScimAsyncCycleStore
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly TContext _context;
    private readonly EfScimStore<TContext> _writer;

    public EfScimAsyncStore(
        TContext context,
        EfScimStore<TContext> writer,
        TimeProvider clock
    )
    {
        _context = context;
        _writer = writer;
        _clock = clock;
    }

    public async Task ExecuteCycleAsync(
        IReadOnlyList<ScimAsyncCycleCreate> creates,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(creates);
        if (creates.Count == 0)
        {
            throw new ArgumentException("Expected a dependency component.", nameof(creates));
        }

        var directory = creates[0].Intent.BatchSlot?.Directory;
        var session = _context.GetService<ScimCreateSession>();
        if (directory is null
            || session.AsyncExecution is not null)
        {
            throw new InvalidOperationException("Expected a pending Bulk component in a clean execution context.");
        }

        var pending = new ScimAsyncExecution[creates.Count];
        for (var i = 0; i < creates.Count; i++)
        {
            var item = creates[i];
            if (item.Intent.Method != ScimHttpMethods.Post
                || item.Intent.SubjectId != item.Create.ReservedId
                || item.Intent.ResourceType != item.Create.Type.Name
                || item.Intent.CollectionKey != ScimScopedKey.ForCollection(item.Create.Type)
                || item.Intent.BatchSlot?.Directory != directory)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    null,
                    "The original circular create binding has changed.");
            }

            pending[i] = CreateExecution(
                item.Intent,
                (snapshot, token) => item.ProtectCompletion(
                    snapshot ?? throw new InvalidOperationException("A circular create completes with a snapshot."),
                    token),
                session);
        }

        await _writer
            .CreateCycleAsync(
                creates
                    .Select(item => item.Create)
                    .ToArray(),
                pending,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public Task AcceptAsync(
        ScimAsyncIntent intent,
        CancellationToken cancellationToken
    ) => _writer.RunMutationAsync(
        intent.Scope,
        (session, _) =>
        {
            Stage(intent, session);

            return Task.FromResult(true);
        },
        null,
        cancellationToken);

    public Task AcceptBatchAsync(
        IReadOnlyList<ScimAsyncIntent> intents,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(intents);
        if (intents.Count == 0)
        {
            throw new ArgumentException("Expected a nonempty Bulk directory.", nameof(intents));
        }

        var first = intents[0];

        return _writer.RunMutationAsync(
            first.Scope,
            (session, _) =>
            {
                HashSet<int> ranks = [];
                for (var i = 0; i < intents.Count; i++)
                {
                    var item = intents[i];
                    if (item.BatchSlot is not { } slot
                        || !Guid.TryParseExact(slot.Directory, "N", out var _)
                        || slot.DirectoryUri != first.BatchSlot?.DirectoryUri
                        || slot.Directory != first.BatchSlot?.Directory
                        || slot.OriginalIndex != i
                        || slot.ExecutionOrder < 0
                        || slot.ExecutionOrder >= intents.Count
                        || !ranks.Add(slot.ExecutionOrder)
                        || item.TransactionId != ScimSecurityEvents.BulkTransaction(slot.Directory, i)
                        || item.Scope.TenantId != first.Scope.TenantId
                        || item.Scope.SourceId != first.Scope.SourceId
                        || item.Scope.ActorId != first.Scope.ActorId)
                    {
                        throw new ArgumentException("Invalid Bulk directory binding.", nameof(intents));
                    }

                    Stage(item, session);
                }

                return Task.FromResult(true);
            },
            null,
            cancellationToken);
    }

    public async Task<IReadOnlyList<ScimAsyncBatchEntry>> DirectoryAsync(
        string directory,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        var operations = _context
            .Set<ScimAsyncOperation>()
            .Where(row => row.Directory == directory
                && row.Tenant == scope.TenantId
                && row.Source == scope.SourceId
                && row.Actor == scope.ActorId);

        // WHY: Inside a store transaction the commit of one part depends on the state of the others. A plain read
        // would answer from the snapshot of an engine that runs under repeatable read.
        if (_context.Database.CurrentTransaction is not null)
        {
            operations = ScimRowLocking.Shared(_context, operations);
        }

        var rows = await operations
            .AsNoTracking()
            .OrderBy(row => row.OriginalIndex)
            .Select(row => new
            {
                row.Directory,
                row.DirectoryUri,
                row.Tenant,
                row.Source,
                row.Actor,
                row.OriginalIndex,
                row.ExecutionOrder,
                row.ResourceType,
                row.CollectionKey,
                row.Method,
                row.SubjectId,
                row.Completed,
                row.Failed,
                row.Status,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .Where(row => row.Directory == directory
                && row.Tenant == scope.TenantId
                && row.Source == scope.SourceId
                && row.Actor == scope.ActorId)
            .Select(row => new ScimAsyncBatchEntry(
                BatchSlot(directory, row.OriginalIndex, row.ExecutionOrder, row.DirectoryUri),
                row.ResourceType,
                row.Method,
                row.SubjectId,
                row.Completed.HasValue
                    ? row.Failed
                    : null)
            {
                CollectionKey = row.CollectionKey,
                Status = row.Completed.HasValue
                    ? row.Status
                    : null,
            })
            .ToArray();
    }

    public async Task<ScimAsyncBacklog> GetBacklogAsync(
        DateTimeOffset activeSince,
        CancellationToken cancellationToken
    )
    {
        var cutoff = activeSince.UtcTicks;
        var pending = _context
            .Set<ScimAsyncOperation>()
            .AsNoTracking()
            .Where(row => row.Revision == 0);

        var waiting = await pending
            .CountAsync(row => row.Started == null, cancellationToken)
            .ConfigureAwait(false);

        var active = await pending
            .CountAsync(row => row.Started >= cutoff, cancellationToken)
            .ConfigureAwait(false);

        var stale = await pending
            .CountAsync(row => row.Started < cutoff, cancellationToken)
            .ConfigureAwait(false);

        return new ScimAsyncBacklog(waiting, active, stale);
    }

    public Task<ScimAsyncRecord?> FindAsync(
        string transactionId,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    ) => FindAsync(transactionId, scope, true, cancellationToken);

    public Task<ScimAsyncRecord?> FindResultAsync(
        string transactionId,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    ) => FindAsync(transactionId, scope, false, cancellationToken);

    private IQueryable<ScimAsyncOperation> ReadableOperations(
        bool includeInput
    )
    {
        var now = _clock.GetUtcNow()
            .UtcTicks;

        return _context
            .Set<ScimAsyncOperation>()
            .AsNoTracking()
            .Select(row => new ScimAsyncOperation
            {
                TransactionId = row.TransactionId,
                Tenant = row.Tenant,
                Source = row.Source,
                Actor = row.Actor,
                ResourceType = row.ResourceType,
                CollectionKey = row.CollectionKey,
                Method = row.Method,
                SubjectId = row.SubjectId,
                Request = includeInput
                    ? row.Request
                    : null,
                SensitiveBody = includeInput && row.SensitiveDeadline > now
                    ? row.SensitiveBody
                    : null,
                SensitiveDeadline = row.SensitiveDeadline,
                Directory = row.Directory,
                DirectoryUri = row.DirectoryUri,
                OriginalIndex = row.OriginalIndex,
                ExecutionOrder = row.ExecutionOrder,
                Accepted = row.Accepted,
                Started = row.Started,
                Attempts = row.Attempts,
                NextAttempt = row.NextAttempt,
                Completed = row.Completed,
                Result = row.Result,
                Revision = row.Revision,
                TraceParent = row.TraceParent,
            });
    }

    private ScimAsyncRecord Record(
        ScimAsyncOperation row
    ) => new(
        new ScimAsyncIntent(
            row.TransactionId,
            new ScimProvisioningScope(row.Tenant, row.Source, row.Actor),
            row.ResourceType,
            row.Method,
            row.SubjectId,
            row.Request ?? [],
            row.SensitiveDeadline
            > _clock.GetUtcNow()
                .UtcTicks
                ? row.SensitiveBody
                : null,
            row.SensitiveDeadline is { } deadline
                ? new DateTimeOffset(deadline, TimeSpan.Zero)
                : null,
            row.Directory is null
                ? null
                : BatchSlot(row.Directory, row.OriginalIndex, row.ExecutionOrder, row.DirectoryUri))
        {
            CollectionKey = row.CollectionKey,
            TraceParent = row.TraceParent,
        },
        new DateTimeOffset(row.Accepted, TimeSpan.Zero),
        row.Completed is { } ticks
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null,
        row.Result,
        row.Revision == 2)
    {
        Started = row.Started is { } started
            ? new DateTimeOffset(started, TimeSpan.Zero)
            : null,
        Attempts = row.Attempts,
        NextAttempt = new DateTimeOffset(row.NextAttempt, TimeSpan.Zero),
    };

    // WHY: A batch row stores its index, execution order and directory URI together with its directory.
    private static ScimAsyncBatchSlot BatchSlot(
        string directory,
        int? index,
        int? order,
        string? uri
    ) => new(directory, index ?? throw PartialSlot(), order ?? throw PartialSlot(), uri ?? throw PartialSlot());

    private static InvalidOperationException PartialSlot() => new("A batch row lacks part of its slot.");
}
