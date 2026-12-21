using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBulkIsolationSpecification<TServer>
{
    // WHY: A granted pair authorizes both operations while the host guard is held, and each authorization waits for
    // the other one. Serial dispatch authorizes outside the guard, so it never waits. The order of the recorded
    // events therefore tells the two apart without timing.
    private sealed class Gate : DbTransactionInterceptor, IScimBulkHostIsolation, IScimDiscoveryAccessResolver,
        IScimProvisioningAccessResolver, IAsyncDisposable
    {
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _hostTransactionCompleted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private volatile bool _held;
        private int _hostTransactions;
        private int _lockRequests;
        private int _met;
        internal int LockRequests => Volatile.Read(ref _lockRequests);
        internal int Met => Volatile.Read(ref _met);
        internal ConcurrentQueue<string> Events { get; } = new();
        internal ConcurrentQueue<Guid> CommitContexts { get; } = new();
        internal ConcurrentQueue<Guid> StagingContexts { get; } = new();
        internal ConcurrentQueue<bool> StagedInTheWriteUnit { get; } = new();
        internal string? HostTransaction { get; set; }
        internal int HostTransactionsCompleted => Volatile.Read(ref _hostTransactions);

        // WHY: The host completes its transaction after the endpoint wrote the response, so a client can hold the
        // response before the host is done.
        internal Task HostTransactionCompletion => _hostTransactionCompleted.Task;
        internal string? RefusedCommit { get; set; }
        internal Func<Task>? WhenAuthorized { get; set; }

        public ValueTask DisposeAsync()
        {
            _held = false;
            return ValueTask.CompletedTask;
        }

        public Task<IAsyncDisposable?> TryLockAsync(
            ClaimsPrincipal caller,
            string tenantId,
            string sourceId,
            ScimBulkCommand first,
            ScimBulkCommand second,
            CancellationToken cancellationToken
        )
        {
            Interlocked.Increment(ref _lockRequests);
            _held = true;

            return Task.FromResult<IAsyncDisposable?>(this);
        }

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                PairScope.TenantId,
                PairScope.SourceId,
                ServiceBase,
                _ => true,
                (_, _) => true,
                resourceTypes: ScimResourceCatalog.Standard.ResourceTypes));

        public async ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            if (operation == ScimProvisioningOperation.Patch)
            {
                Events.Enqueue(Authorized);
                if (_held)
                {
                    if (Interlocked.Increment(ref _met) == 2)
                    {
                        _both.TrySetResult();
                    }

                    await _both.Task.WaitAsync(cancellationToken);
                }

                if (WhenAuthorized is { } observe)
                {
                    await observe();
                }
            }

            return new ScimProvisioningAccess(PairScope, ServiceBase, _ => true, (_, _) => true, (_, _) => true);
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            // WHY: The statements of the unit were sent inside its transaction; the engine refuses only the commit.
            if (RefusedCommit is { } refused
                && eventData
                    .Context
                    ?.ChangeTracker
                    .Entries<ScimJournalEntry>()
                    .Any(row => row.Entity.ResourceId == refused)
                == true)
            {
                throw new CommitRefusal();
            }

            return new ValueTask<InterceptionResult>(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.Context is { } context
                && context
                    .ChangeTracker
                    .Entries<ScimJournalEntry>()
                    .Any())
            {
                Events.Enqueue(Committed);
                CommitContexts.Enqueue(context.ContextId.InstanceId);
            }

            return Task.CompletedTask;
        }

        internal void CompleteHostTransaction()
        {
            Interlocked.Increment(ref _hostTransactions);
            _hostTransactionCompleted.TrySetResult();
        }

        internal void Reset()
        {
            Events.Clear();
            CommitContexts.Clear();
            StagingContexts.Clear();
            StagedInTheWriteUnit.Clear();
        }
    }

    private sealed class CommitRefusal : DbException;

    // WHY: The service container creates the mapping with the context of its own scope.
    [UsedImplicitly]
    private sealed class StoreEffects : IScimResourceMapping<Store>
    {
        private readonly Gate _gate;
        private readonly Store _own;

        public StoreEffects(
            Store own,
            Gate gate
        )
        {
            _own = own;
            _gate = gate;
        }

        public Task StageAsync(
            Store context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            if (Effect.From(before, after) is { } effect)
            {
                context.Effects.Add(effect);
                _gate.StagingContexts.Enqueue(context.ContextId.InstanceId);
                _gate.StagedInTheWriteUnit.Enqueue(
                    ReferenceEquals(context, _own) && context.Database.CurrentTransaction is not null);
            }

            return Task.CompletedTask;
        }
    }

    // WHY: The service container creates the mapping.
    [UsedImplicitly]
    private sealed class ApplicationEffects : IScimResourceMapping<Application>
    {
        private readonly Gate _gate;

        public ApplicationEffects(
            Gate gate
        )
        {
            _gate = gate;
        }

        public Task StageAsync(
            Application context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            if (Effect.From(before, after) is { } effect)
            {
                context.Effects.Add(effect);
                _gate.StagedInTheWriteUnit.Enqueue(context.Database.CurrentTransaction is not null);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class Receiver : IScimTargetReceiver
    {
        private int _calls;
        internal int Calls => Volatile.Read(ref _calls);

        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(true);

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Confirmed));
        }
    }
}
