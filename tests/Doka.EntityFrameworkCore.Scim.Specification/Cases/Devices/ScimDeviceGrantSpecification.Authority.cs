using Doka.Scim.Protocol.Async;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceGrantSpecification<TServer>
{
    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    private sealed class Authority : IScimAsyncAuthority, IScimDeviceGrantAuthority,
        IScimDeviceCreatorLifecycleAuthority, IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver
    {
        private readonly SecurityKey _key;

        public Authority(
            SecurityKey key
        )
        {
            _key = key;
        }

        internal SecurityKey Key => _key;
        internal TaskCompletionSource WorkerWaiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseWorker { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal ScimDeviceCreatorDecision? Verified { get; set; }

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimProvisioningScope?>(
            new ScimProvisioningScope(
                "tenant",
                "idp",
                Assert.IsType<string>(
                    Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
                        .Name,
                    exactMatch: false)));

        public async Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        )
        {
            WorkerWaiting.TrySetResult();
            await ReleaseWorker.Task.WaitAsync(cancellationToken);

            return new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, original.ActorId)], "fixture"));
        }

        public Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAsyncGrant?>(
            new ScimAsyncGrant(
                new ScimProvisioningScope(
                    "tenant",
                    "idp",
                    Assert.IsType<string>(
                        Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
                            .Name,
                        exactMatch: false)),
                ScimDeviceResourceTypes.Device,
                "revision",
                "issuer",
                "idp",
                new SigningCredentials(_key, SecurityAlgorithms.EcdsaSha256)));

        public Task<bool> AuthorizeAsync(
            ScimProvisioningScope scope,
            ScimDeviceCreatorDecision decision,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            scope is { ActorId: "admin", TenantId: "tenant", SourceId: "idp" } && decision == Verified);

        public bool CanManage(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            string targetActor,
            bool actingAsCreator,
            ScimDeviceDelegatedOperations newRights,
            string reason,
            string policyGeneration
        ) => actingAsCreator;

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                "tenant",
                "idp",
                ScimDeviceGrantValues.Shared.Base,
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimDeviceResourceTypes.Device]));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition type,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                new ScimProvisioningScope(
                    "tenant",
                    "idp",
                    Assert.IsType<string>(
                        Assert.IsType<IIdentity>(caller.Identity, exactMatch: false)
                            .Name,
                        exactMatch: false)),
                ScimDeviceGrantValues.Shared.Base,
                _ => true,
                (_, _) => true,
                (_, _) => true,
                new ScimSearchGrant(null, "all", new ScimSearchOptions { RequireCursorTotal = true })));
    }
}
