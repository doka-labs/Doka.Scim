namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed partial class ScimEntraRuleHost
{
    internal enum Setup
    {
        /// <summary>New database, registered profile authority, synchronous writes only.</summary>
        Complete,

        /// <summary>As <see cref="Complete" />, and a write may be accepted for later execution.</summary>
        QueuedWrites,

        /// <summary>A further provider on a database another host created, without a profile authority.</summary>
        SecondHostWithoutAuthority,
    }

    /// <summary>One unit of work that waits inside its transaction, before it saves, until it is released.</summary>
    internal sealed class Hold
    {
        private readonly TaskCompletionSource _contended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _readsLock;
        private volatile string? _table;
        private volatile bool _waiting = true;

        internal Hold(
            Func<DbContext, bool> matches
        )
        {
            Matches = matches;
        }

        internal Func<DbContext, bool> Matches { get; }

        internal DbContext? Context { get; private set; }

        /// <summary>Completes when the unit is inside its transaction and about to save.</summary>
        internal Task Reached => _reached.Task;

        /// <summary>
        /// Completes when another unit asks the database for the lock this unit owns: the write of the inventory
        /// coordination row, on SQL Server also its read, or the transaction itself on an engine that admits one
        /// writing transaction.
        /// </summary>
        internal Task Contended => _contended.Task;

        internal void Release() => _released.TrySetResult();

        internal async ValueTask WaitAsync(
            DbContext context,
            CancellationToken cancellationToken
        )
        {
            // WHY: SQLite takes its one write lock when the transaction begins. The other engines take the
            // inventory lock with the statement that writes the coordination row.
            _table = context.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
                ? null
                : (context.Model.FindEntityType(typeof(ScimEntraBindingState))
                    ?? throw new InvalidOperationException("The model has no binding state.")).GetTableName();

            // WHY: SQL Server runs the units serializable without row versions, so a read of the coordination row
            // already waits for the key-range lock of a unit that wrote that key, even before the row exists.
            _readsLock = context.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer";

            Context = context;
            _reached.TrySetResult();
            try
            {
                await _released.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                _waiting = false;
            }
        }

        internal void Contend(
            DbContext? context,
            string? statement
        )
        {
            if (!_waiting
                || Context is null
                || ReferenceEquals(Context, context))
            {
                return;
            }

            var requestsLock = _table is null
                ? statement is null
                : statement is not null
                && statement.Contains(_table, StringComparison.Ordinal)
                && (statement.Contains("UPDATE", StringComparison.OrdinalIgnoreCase)
                    || statement.Contains("INSERT", StringComparison.OrdinalIgnoreCase)
                    || (_readsLock && statement.Contains("SELECT", StringComparison.OrdinalIgnoreCase)));

            if (requestsLock)
            {
                _contended.TrySetResult();
            }
        }
    }

    internal sealed class OverlapGate
    {
        private readonly List<Hold> _holds = [];
        private readonly Lock _sync = new();

        internal Hold Arm(
            Func<DbContext, bool> matches
        )
        {
            var hold = new Hold(matches);
            lock (_sync)
            {
                _holds.Add(hold);
            }

            return hold;
        }

        internal ValueTask HoldAsync(
            DbContext context,
            CancellationToken cancellationToken
        )
        {
            Hold? hold;
            lock (_sync)
            {
                hold = _holds.FirstOrDefault(item => item.Context is null && item.Matches(context));
                if (hold is null)
                {
                    return ValueTask.CompletedTask;
                }
            }

            return hold.WaitAsync(context, cancellationToken);
        }

        internal void Contend(
            DbContext? context,
            string? statement
        )
        {
            Hold[] holds;
            lock (_sync)
            {
                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                holds = _holds.ToArray();
            }

            foreach (var hold in holds)
            {
                hold.Contend(context, statement);
            }
        }
    }

    private sealed class HoldingSave : SaveChangesInterceptor
    {
        private readonly OverlapGate _gate;

        public HoldingSave(
            OverlapGate gate
        )
        {
            _gate = gate;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            await _gate.HoldAsync(Assert.IsType<DbContext>(eventData.Context, exactMatch: false), cancellationToken);
            return result;
        }
    }

    private sealed class ArrivingTransaction : DbTransactionInterceptor
    {
        private readonly OverlapGate _gate;

        public ArrivingTransaction(
            OverlapGate gate
        )
        {
            _gate = gate;
        }

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            _gate.Contend(eventData.Context, null);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ArrivingStatement : DbCommandInterceptor
    {
        private readonly OverlapGate _gate;

        public ArrivingStatement(
            OverlapGate gate
        )
        {
            _gate = gate;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            _gate.Contend(eventData.Context, command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            _gate.Contend(eventData.Context, command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    internal sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    internal sealed class Authority : IScimEntraProfileAuthority
    {
        internal ConcurrentDictionary<string, bool> Concealed { get; } = new(StringComparer.Ordinal);

        internal bool DisclosesDetail { get; set; } = true;

        public bool CanManage(
            ScimProvisioningScope administrator,
            string connectionId
        ) => administrator.ActorId == "administrator";

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimEntraConflict rule,
            string resourceId
        ) => administrator.ActorId == "administrator" && !Concealed.ContainsKey(resourceId);

        public string? DescribeWriteConflict(
            ScimEntraConflict rule
        ) => !DisclosesDetail
            ? null
            : rule == ScimEntraConflict.GroupDisplayName
                ? GroupDetail
                : EmailDetail;
    }

    private sealed class Access : IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver
    {
        private static Uri ServiceBase => new("https://scim.example/scim/");

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                "tenant",
                Scope(caller)
                    .SourceId,
                ServiceBase,
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            var scope = Scope(caller);

            return ValueTask.FromResult<ScimProvisioningAccess?>(
                new ScimProvisioningAccess(
                    scope,
                    ServiceBase,
                    _ => true,
                    (_, _) => true,
                    (_, _) => true,
                    new ScimSearchGrant(null, "test-policy")));
        }

        /// <summary>Gets the profile of the channel a caller runs as: a caller with a connection uses Entra.</summary>
        internal static ScimCompatibilityProfile ProfileOf(
            ClaimsPrincipal caller
        ) => Scope(caller)
            .EntraConnectionId is null
            ? ScimCompatibilityProfile.Default
            : ScimCompatibilityProfile.Entra;

        internal static ScimProvisioningScope Scope(
            ClaimsPrincipal caller
        )
        {
            var name = caller.Identity?.Name ?? throw new InvalidOperationException("The caller has no name.");
            var parts = name.Split('/');
            var scope = new ScimProvisioningScope("tenant", parts[0], "client");

            return parts.Length == 2
                ? scope.WithEntraConnection(parts[1])
                : scope;
        }
    }
}
