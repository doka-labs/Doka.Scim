using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Events;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncOperationSpecification<TServer>
{
    /// <summary>
    ///     A channel without HTTP: the host's services with the channel's access, asynchronous authority, options,
    ///     protection and admission, for the requests and for the scopes the executor opens.
    /// </summary>
    private sealed class Channel : IServiceScopeFactory, IDisposable
    {
        private readonly Authority _authority;
        private readonly IDataProtectionProvider _protection = new ScimRetainedKeyRing();

        internal Channel(
            ServiceProvider root,
            bool grants,
            bool publishes = false
        )
        {
            Root = root;
            _authority = new Authority(grants, publishes);
            Admission = new RecordingAdmission(Clock);
        }

        internal ServiceProvider Root { get; }

        /// <summary>Gets the key that verifies the results of the channel.</summary>
        internal SecurityKey Key => _authority.Key;

        internal ScimResourceCatalog Catalog { get; } = new([ScimIdentityResourceTypes.User]);

        private StepClock Clock { get; } = new();

        internal RecordingAdmission Admission { get; }

        private ScimAsyncOptions Options { get; } = new();

        /// <summary>
        ///     Gets or sets the channel services of the operations; null uses one channel with every right.
        /// </summary>
        internal IServiceProvider? Channels { get; set; }

        public void Dispose() => _authority.Dispose();

        public IServiceScope CreateScope() => new Scope(this, Root.CreateAsyncScope());

        internal static ClaimsPrincipal Principal()
            => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "client")], "channel"));

        /// <summary>
        ///     Gets what the acceptance needs from the channel: a reception on its clock and its admission.
        /// </summary>
        internal ScimAsyncChannel Async(
            string[] prefer,
            string route
        ) => new(() => new ScimAsyncReception(Clock, Clock.GetTimestamp()), () => Admission, prefer, route);

        internal IServiceProvider Wrap(
            IServiceProvider scope
        ) => new Services(this, scope);

        /// <summary>Creates the executor the channel's worker runs its passes with.</summary>
        internal ScimAsyncExecutor Executor(
            TimeProvider? clock = null
        ) => new(
            this,
            clock ?? TimeProvider.System,
            Options,
            new ScimAsyncExecutionHost(
                _ => Admission,
                _ => null,
                (_, route, _) => route == Route
                    ? [Catalog]
                    : [],
                () => 0),
            NullLogger.Instance);

        private object? Override(
            Type serviceType
        )
        {
            if (ScimTestChannels.IsChannelService(serviceType))
            {
                return (Channels
                    ?? ScimTestChannels.ServicesFor(
                        ScimResourceCatalog.Standard,
                        ScimResourceOperationValues.Scope.TenantId)).GetService(serviceType);
            }

            if (serviceType == typeof(IScimProvisioningAccessResolver)
                || serviceType == typeof(IScimDiscoveryAccessResolver))
            {
                return _authority;
            }

            if (serviceType == typeof(IScimAsyncAuthority))
            {
                return _authority;
            }

            if (serviceType == typeof(ScimAsyncOptions))
            {
                return Options;
            }

            if (serviceType == typeof(IDataProtectionProvider))
            {
                return _protection;
            }

            return serviceType == typeof(TimeProvider)
                ? TimeProvider.System
                : null;
        }

        private sealed class Services : IServiceProvider
        {
            private readonly Channel _channel;
            private readonly IServiceProvider _scope;

            internal Services(
                Channel channel,
                IServiceProvider scope
            )
            {
                _channel = channel;
                _scope = scope;
            }

            public object? GetService(
                Type serviceType
            ) => _channel.Override(serviceType) ?? _scope.GetService(serviceType);
        }

        private sealed class Scope : IServiceScope, IAsyncDisposable
        {
            private readonly AsyncServiceScope _scope;

            internal Scope(
                Channel channel,
                AsyncServiceScope scope
            )
            {
                _scope = scope;
                ServiceProvider = channel.Wrap(scope.ServiceProvider);
            }

            public ValueTask DisposeAsync() => _scope.DisposeAsync();

            public IServiceProvider ServiceProvider { get; }

            public void Dispose() => _scope.Dispose();
        }
    }

    /// <summary>
    ///     The channel's access and asynchronous authority: every write of the client is granted, and asynchronous
    ///     execution and the identity of its results only when the channel grants them.
    /// </summary>
    private sealed class Authority : IScimProvisioningAccessResolver, IScimDiscoveryAccessResolver, IScimAsyncAuthority,
        IDisposable
    {
        private readonly bool _grants;
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly bool _publishes;

        internal Authority(
            bool grants,
            bool publishes
        )
        {
            _grants = grants;
            _publishes = publishes;
            Key = new ECDsaSecurityKey(_key);
        }

        internal SecurityKey Key { get; }

        /// <summary>Gets the feed that receives the completion SETs of a publishing channel.</summary>
        internal static ScimSetFeed CompletionFeed => new(
            ScimResourceOperationValues.Scope,
            "completions",
            "revision",
            "issuer",
            "audience",
            ScimResourceOperationValues.Scope.ActorId);

        public void Dispose() => _key.Dispose();

        public Task<ScimProvisioningScope?> IdentifyAsync(
            ClaimsPrincipal caller,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            _grants
                ? ScimResourceOperationValues.Scope
                : null);

        public Task<ClaimsPrincipal?> RestoreAsync(
            ScimProvisioningScope original,
            CancellationToken cancellationToken
        ) => Task.FromResult<ClaimsPrincipal?>(Channel.Principal());

        public Task<ScimAsyncGrant?> ResolveAsync(
            ClaimsPrincipal caller,
            string resourceType,
            string method,
            string? resourceId,
            bool historicalResult,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            _grants && resourceType == ScimIdentityResourceTypes.User.Name
                ? new ScimAsyncGrant(
                    ScimResourceOperationValues.Scope,
                    ScimIdentityResourceTypes.User,
                    "revision",
                    "issuer",
                    "audience",
                    new SigningCredentials(Key, SecurityAlgorithms.EcdsaSha256),
                    CompletionFeed: _publishes
                        ? CompletionFeed
                        : null)
                : null);

        public ValueTask<ScimDiscoveryAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimDiscoveryEndpoint endpoint,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimDiscoveryAccess?>(
            new ScimDiscoveryAccess(
                ScimResourceOperationValues.Scope.TenantId,
                ScimResourceOperationValues.Scope.SourceId,
                ScimResourceOperationValues.ServiceBase,
                _ => true,
                (_, _) => true,
                resourceTypes: [ScimIdentityResourceTypes.User]));

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(
                ScimResourceOperationValues.Scope,
                ScimResourceOperationValues.ServiceBase,
                _ => true,
                (_, _) => true,
                (_, _) => true));
    }
}
