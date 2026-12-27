using System.Text.RegularExpressions;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Events;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed partial class ScimAsyncRetryLab
{
    /// <summary>A clock that stands still until the case moves it; no deadline ever fires on its own.</summary>
    internal sealed class RetryClock : TimeProvider
    {
        internal static readonly DateTimeOffset Start = new(
            2026,
            1,
            1,
            0,
            0,
            0,
            TimeSpan.Zero);

        internal DateTimeOffset Now { get; set; } = Start;

        public override DateTimeOffset GetUtcNow() => Now;

        public override long GetTimestamp() => 0;

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        ) => new IdleTimer();

        private sealed class IdleTimer : ITimer
        {
            public bool Change(
                TimeSpan dueTime,
                TimeSpan period
            ) => true;

            public void Dispose() { }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>
    ///     Records every attempt to write a user inside its transaction and lets the case fail or hold it.
    /// </summary>
    internal sealed class RetryWrites : IScimResourceMapping<Host>
    {
        internal ConcurrentQueue<string> Attempts { get; } = new();

        /// <summary>Runs inside the transaction of each write with the name of the user.</summary>
        private Func<string, Task> OnWrite { get; set; } = _ => Task.CompletedTask;

        public async Task StageAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            var name = change
                    .After
                    ?.Resource
                    .GetProperty("userName")
                    .GetString()
                ?? throw new InvalidOperationException("The lab never deletes users.");

            Attempts.Enqueue(name);
            await OnWrite(name);
        }

        /// <summary>Fails every write of the named users with a status that a later attempt can overcome.</summary>
        internal void FailFor(
            params string[] names
        ) => OnWrite = name => names.Contains(name)
            ? Task.FromException(new ScimProtocolException(503, null, "The directory is unavailable."))
            : Task.CompletedTask;

        internal int Count(
            string name
        ) => Attempts.Count(attempt => attempt == name);
    }

    /// <summary>Holds a worker right after it claimed an operation, or fails its updates.</summary>
    internal sealed class RetryStatements : DbCommandInterceptor
    {
        private Gate? _claim;
        private Regex? _failing;
        private int _failures;

        /// <summary>Holds the next worker that has claimed an operation.</summary>
        internal Gate HoldTheNextClaim() => _claim = new Gate();

        /// <summary>Fails the next updates of an operation that match the pattern before they run.</summary>
        internal void FailTheNextUpdates(
            string pattern,
            int count = 1
        )
        {
            _failing = new Regex(pattern, RegexOptions.CultureInvariant);
            _failures = count;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            FailIfChosen(command);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            FailIfChosen(command);

            return ValueTask.FromResult(result);
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal)
                && command.CommandText.Contains("ScimAsyncOperations", StringComparison.Ordinal)
                && command.CommandText.Contains("Started", StringComparison.Ordinal)
                && result == 1
                && Interlocked.Exchange(ref _claim, null) is { } gate)
            {
                await gate.PassAsync();
            }

            return result;
        }

        private void FailIfChosen(
            DbCommand command
        )
        {
            if (_failures == 0
                || !command.CommandText.Contains("UPDATE", StringComparison.Ordinal)
                || !command.CommandText.Contains("ScimAsyncOperations", StringComparison.Ordinal)
                || _failing?.IsMatch(command.CommandText) is not true)
            {
                return;
            }

            _failures--;

            throw new InvalidOperationException("The database refuses this update.");
        }
    }

    /// <summary>A point a worker reaches and leaves only when the case lets it.</summary>
    internal sealed class Gate
    {
        private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Waits until the worker is held, and fails when it ends without reaching the point.</summary>
        internal async Task ReachedByAsync(
            Task worker
        )
        {
            if (await Task.WhenAny(_reached.Task, worker) == worker)
            {
                await worker;

                throw new InvalidOperationException("The worker ended before it reached the point.");
            }
        }

        internal void Open() => _open.TrySetResult();

        internal Task PassAsync()
        {
            _reached.TrySetResult();

            return _open.Task;
        }
    }

    /// <summary>Restores callers as the case decides and signs every completion for one feed.</summary>
    internal sealed class RetryAuthority : IScimAsyncAuthority, IScimProvisioningAccessResolver,
        IScimDiscoveryAccessResolver, IDisposable
    {
        private static readonly Uri s_base = new("https://scim.example/scim/");
        private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly SigningCredentials _signing;

        internal RetryAuthority()
        {
            _signing = new SigningCredentials(new ECDsaSecurityKey(_signer), SecurityAlgorithms.EcdsaSha256);
        }

        /// <summary>Answers whether the caller of the actor can be restored now.</summary>
        internal Func<string, Task<bool>> CanRestore { get; set; } = _ => Task.FromResult(true);

        /// <summary>Whether the host confirms that a caller it cannot restore is gone for good.</summary>
        internal bool ConfirmsDenial { get; set; }

        /// <summary>The method whose operations the host grants nobody at the moment.</summary>
        internal string? WithheldMethod { get; set; }

        /// <summary>The actors whose restoration the worker asked for.</summary>
        internal ConcurrentQueue<string> Restorations { get; } = new();

        public void Dispose() => _signer.Dispose();

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimProvisioningScope?>(ScopeOf(caller));

        public async Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        )
        {
            Restorations.Enqueue(original.ActorId);

            return await CanRestore(original.ActorId)
                ? Principal(original.ActorId)
                : null;
        }

        public Task<ScimAsyncGrant?> ConfirmExecutionDenialAsync(
            ScimProvisioningScope owner,
            string resourceType,
            string method,
            string subjectId,
            string transactionId,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            ConfirmsDenial
                ? Grant(Scope(owner.ActorId), resourceType)
                : null);

        public Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            method == WithheldMethod
                ? null
                : Grant(ScopeOf(caller), resourceType));

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                "tenant",
                "source",
                s_base,
                _ => true,
                (_, _) => true,
                resourceTypes: ScimResourceCatalog.Standard.ResourceTypes));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(ScopeOf(caller), s_base, _ => true, (_, _) => true, (_, _) => true));

        internal static ClaimsPrincipal Principal(
            string actor
        ) => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, actor)], "fixture"));

        internal static ScimProvisioningScope Scope(
            string actor
        ) => new("tenant", "source", actor);

        private static ScimProvisioningScope ScopeOf(
            ClaimsPrincipal caller
        ) => Scope(caller.Identity?.Name ?? throw new InvalidOperationException("The caller has no name."));

        private ScimAsyncGrant Grant(
            ScimProvisioningScope scope,
            string resourceType
        ) => new(
            scope,
            resourceType == ScimIdentityResourceTypes.Group.Name
                ? ScimIdentityResourceTypes.Group
                : ScimIdentityResourceTypes.User,
            "one",
            "issuer",
            "recipient",
            _signing,
            CompletionFeed: new ScimSetFeed(scope, "completions", "one", "issuer", "recipient", scope.ActorId));
    }
}
