using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private sealed class PhaseClock : TimeProvider
    {
        private int _calls;
        internal int ExpireAt { get; set; } = int.MaxValue;

        public override long GetTimestamp() => Interlocked.Increment(ref _calls) < ExpireAt
            ? 0
            : checked((long)TimeSpan.FromDays(2)
                    .TotalSeconds
                * TimestampFrequency);
    }

    private sealed class Isolation : IScimBulkHostIsolation, IAsyncDisposable
    {
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _attempts;
        private int _lockRequests;
        internal ScimLogicalWriteIdentity? LogicalWrite { get; set; }
        internal string Actor { get; set; } = "actor";
        internal bool DiscloseObjectDenial { get; set; }
        internal bool BulkDisabled { get; set; }
        internal bool DiscoveryUnavailable { get; set; }
        internal string? HiddenField { get; set; }
        internal Action? OnGroupAuthorization { get; set; }
        internal Action<ClaimsPrincipal, string?>? OnPatchAuthorization { get; set; }
        internal Action<ClaimsPrincipal, ScimProvisioningOperation, string?>? OnWriteAuthorization { get; set; }
        internal Func<string?, CancellationToken, Task>? AfterMeet { get; set; }
        internal Func<ClaimsPrincipal, (string Tenant, string Source)>? Inventory { get; set; }
        internal string? BoundConnection { get; set; }
        internal ConcurrentQueue<string> LockedInventories { get; } = new();
        internal bool LockAnyMethod { get; set; }
        internal bool DeclineLock { get; set; }
        internal bool AllowGroup { get; set; }
        internal bool AllowDisplayName { get; set; }
        internal bool DirectBulkCredentials { get; set; }
        internal string? HiddenEnrollmentField { get; set; }
        internal ScimServiceCapabilities? Capabilities { get; set; }

        internal Uri ServiceBase
        {
            get => field ?? throw new InvalidOperationException("ServiceBase is read before the scenario sets it.");
            set;
        }

        internal ScimResourceTypeDefinition[] ResourceTypes { get; set; } = [];
        internal int Attempts => Volatile.Read(ref _attempts);
        internal int LockRequests => Volatile.Read(ref _lockRequests);
        internal bool Held { get; private set; }

        public ValueTask DisposeAsync()
        {
            Held = false;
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
            LockedInventories.Enqueue(tenantId + "/" + sourceId);
            if (DeclineLock || (!LockAnyMethod && (first.Method != "PATCH" || second.Method != "PATCH")))
            {
                return Task.FromResult<IAsyncDisposable?>(null);
            }

            Held = true;

            return Task.FromResult<IAsyncDisposable?>(this);
        }

        internal async Task MeetAsync(
            CancellationToken cancellationToken
        )
        {
            if (Interlocked.Increment(ref _attempts) == 2)
            {
                _both.TrySetResult();
            }

            // WHY: Both authorizations of a leased pair must be in flight at once; a serialized pair never meets and
            // the request stays open until its token is cancelled.
            await _both.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }
    }

    private sealed class Access : IScimDiscoveryAccessResolver, IScimProvisioningAccessResolver
    {
        private readonly Isolation _isolation;

        public Access(
            Isolation isolation
        )
        {
            _isolation = isolation;
        }

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(
            _isolation.DiscoveryUnavailable
                ? null
                : new ScimDiscoveryAccess(
                    (_isolation.Inventory?.Invoke(caller) ?? ("one", "source")).Tenant,
                    (_isolation.Inventory?.Invoke(caller) ?? ("one", "source")).Source,
                    _isolation.ServiceBase,
                    _ => true,
                    (_, _) => true,
                    resourceTypes: _isolation.ResourceTypes,
                    capabilities: _isolation.BulkDisabled
                        ? new ScimServiceCapabilities(
                            [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer")],
                            bulkMaxOperations: 0)
                        : _isolation.Capabilities));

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
                _isolation.OnPatchAuthorization?.Invoke(caller, resourceId);
            }

            if (operation is not (ScimProvisioningOperation.Read or ScimProvisioningOperation.Search))
            {
                _isolation.OnWriteAuthorization?.Invoke(caller, operation, resourceId);
                if (_isolation.Held)
                {
                    await _isolation.MeetAsync(cancellationToken);
                    if (_isolation.AfterMeet is { } afterMeet)
                    {
                        await afterMeet(resourceId, cancellationToken);
                    }
                }
            }

            if (resourceType == ScimIdentityResourceTypes.Group)
            {
                _isolation.OnGroupAuthorization?.Invoke();
            }

            var hiddenField = _isolation.HiddenField;
            var (tenant, source) = _isolation.Inventory?.Invoke(caller) ?? ("one", "source");
            var scope = new ScimProvisioningScope(
                tenant,
                resourceType == ScimIdentityResourceTypes.Group && !_isolation.AllowGroup
                    ? "other"
                    : source,
                _isolation.Actor,
                discloseObjectDenial: _isolation.DiscloseObjectDenial);

            if (_isolation.BoundConnection is { } connection)
            {
                scope = scope.WithEntraConnection(connection);
            }

            if (_isolation.HiddenEnrollmentField is { } field)
            {
                scope = scope.WithEnrollmentResponse(path => path != field);
            }

            return new ScimProvisioningAccess(
                scope,
                _isolation.ServiceBase,
                _ => true,
                (_, name) => (name != "displayName" || _isolation.AllowDisplayName) && name != hiddenField,
                (_, _) => true)
            {
                LogicalWrite = _isolation.LogicalWrite,
                AllowDirectBulkCredentials = _isolation.DirectBulkCredentials,
            };
        }
    }

    private sealed class DeviceRouting : IScimEnterpriseEndpointResolver, IScimEndpointAuthenticationPolicy
    {
        public ScimEndpointAuthentication ChooseAuthentication(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            JsonElement certificateInfo
        ) => ScimEndpointAuthentication.Prearranged;

        public Task<ScimEnterpriseEndpoints?> ResolveAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string deviceId,
            IReadOnlyList<string> endpointApplicationIds,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimEnterpriseEndpoints?>(
            new ScimEnterpriseEndpoints("https://control.example/" + deviceId));
    }

    private sealed class AfterBulkCommit : DbTransactionInterceptor
    {
        private readonly Action<int> _action;
        private int _commits;

        public AfterBulkCommit(
            Action<int> action
        )
        {
            _action = action;
        }

        internal int Commits => Volatile.Read(ref _commits);

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData
                    .Context
                    ?.ChangeTracker
                    .Entries<ScimJournalEntry>()
                    .Any()
                == true)
            {
                _action(Interlocked.Increment(ref _commits));
            }

            return Task.CompletedTask;
        }
    }

    private sealed class CapturedJournal : ScimJournalPolicy
    {
        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => true;
    }

    private sealed class NativeDelivery : IScimDeviceCredentialDisclosure, IScimEndpointAuthenticationPolicy,
        IScimResourceMapping<HostContext>
    {
        public NativeDelivery(
            bool allowed
        )
        {
            Allowed = allowed;
        }

        internal bool Allowed { get; set; }
        internal List<JsonElement> Exports { get; } = [];

        public string GetRevision(
            ScimProvisioningScope scope
        ) => "bulk-fixture";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => Allowed && scope is { ActorId: "actor", TenantId: "one", SourceId: "source" };

        public ScimEndpointAuthentication ChooseAuthentication(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            JsonElement certificateInfo
        ) => certificateInfo.ValueKind == JsonValueKind.Object
            ? ScimEndpointAuthentication.Certificate
            : ScimEndpointAuthentication.Token;

        public Task StageAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            if (change.After is not null)
            {
                Exports.Add(change.After.Resource.Clone());
            }

            return Task.CompletedTask;
        }
    }
}
