namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Integrates a qualified FDO owner with the source transaction and the ordinary outbox dispatcher.</summary>
[PublicAPI]
public static class ScimFdoOwnerRegistration
{
    extension(
        IServiceCollection services
    )
    {
        /// <summary>Adds one host-authorized FDO owner binding using the generic ordered delivery
        /// infrastructure.</summary>
        public IServiceCollection AddScimFdoOwner<TContext, TOwner>(
            ScimFdoOwnerRoute route,
            ScimDeliveryOptions? delivery = null
        )
            where TContext : DbContext
            where TOwner : class, IScimFdoOwner
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(route);
            delivery ??= new ScimDeliveryOptions();
            delivery.Validate();
            services.AddSingleton(new Route(typeof(TContext), route));
            services.TryAddScoped<TOwner>();
            services.TryAddScoped<IScimFdoVoucherProcessor, OwnerStage>();
            services.AddSingleton<IScimResourceMapping<TContext>>(new FdoMapping<TContext>(route));
            services.AddSingleton<IScimDeliveryRegistration>(new Dispatch<TContext, TOwner>(route, delivery));

            return services;
        }
    }

    internal static Task StageVoucherAsync<TContext>(
        IScimFdoVoucherProcessor processor,
        TContext context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        ReadOnlyMemory<byte> voucherPem,
        CancellationToken cancellationToken
    )
        where TContext : DbContext => processor is OwnerStage builtIn
        ? builtIn.StageForContextAsync(
            typeof(TContext),
            context,
            scope,
            type,
            resourceId,
            voucherPem,
            cancellationToken)
        : processor.StageAsync(context, scope, type, resourceId, voucherPem, cancellationToken);

    private sealed record Route(
        Type ContextType,
        ScimFdoOwnerRoute Value
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OwnerStage : IScimFdoVoucherProcessor
    {
        private readonly TimeProvider _clock;
        private readonly IScimFdoTransferProtection _protection;
        private readonly IEnumerable<Route> _routes;

        public OwnerStage(
            IEnumerable<Route> routes,
            IScimFdoTransferProtection protection,
            TimeProvider clock
        )
        {
            _routes = routes;
            _protection = protection;
            _clock = clock;
        }

        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            string resourceId,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        ) => StageAsync(context, scope, ScimDeviceResourceTypes.Device, resourceId, voucherPem, cancellationToken);

        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            var ownerType = context.GetService<IDbContextOptions>() is DbContextOptions options
                ? options.ContextType
                : context.GetType();

            return StageForContextAsync(
                ownerType,
                context,
                scope,
                type,
                resourceId,
                voucherPem,
                cancellationToken);
        }

        internal Task StageForContextAsync(
            Type writerType,
            DbContext context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var route = _routes
                .Single(binding => binding.ContextType == writerType && binding.Value.Matches(scope, type))
                .Value;

            var session = context.GetService<ScimCreateSession>();
            if (context.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException("The selected FDO owner requires the source transaction.");
            }

            var message = new ScimFdoTransferRecord
            {
                OperationId = session.OperationId,
                Source = scope.SourceId,
                Tenant = scope.TenantId,
                Actor = scope.ActorId,
                ResourceId = resourceId,
                Owner = route.Profile.Target,
                Mapping = route.Profile.Mapping,
                Generation = route.Profile.Generation,
                ExpiresTicks = _clock
                    .GetUtcNow()
                    .Add(route.TransferLifetime)
                    .UtcTicks,
                Revision = 1,
            };

            var bytes = voucherPem.ToArray();
            try
            {
                message.Envelope = _protection.Protect(message.Binding(), bytes);
                if (message.Envelope is null
                    || message.Envelope.Length == 0
                    || bytes
                        .AsSpan()
                        .SequenceEqual(message.Envelope))
                {
                    throw new InvalidOperationException("The FDO transfer requires an authenticated envelope.");
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }

            session.Approve(context.Add(message));

            return Task.CompletedTask;
        }
    }

    private sealed class FdoMapping<TContext> : IScimResourceMapping<TContext>
        where TContext : DbContext
    {
        private readonly ScimDeliveryMapping<TContext> _mapping;
        private readonly ScimFdoOwnerRoute _route;

        public FdoMapping(
            ScimFdoOwnerRoute route
        )
        {
            _route = route;
            _mapping = new ScimDeliveryMapping<TContext>(route.Profile);
        }

        public Task StageAsync(
            TContext context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        )
        {
            if (!_route.Matches(scope, type))
            {
                return Task.CompletedTask;
            }

            var operation = context.GetService<ScimCreateSession>()
                .OperationId;

            var transfer = context
                .ChangeTracker
                .Entries<ScimFdoTransferRecord>()
                .Any(entry => entry.State == EntityState.Added
                    && entry.Entity.OperationId == operation
                    && entry.Entity.Owner == _route.Profile.Target
                    && entry.Entity.Mapping == _route.Profile.Mapping
                    && entry.Entity.Generation == _route.Profile.Generation);

            return transfer
                ? _mapping.StageAsync(context, scope, type, before, after, cancellationToken)
                : Task.CompletedTask;
        }
    }

    private sealed class Dispatch<TContext, TOwner> : IScimDeliveryRegistration
        where TContext : DbContext
        where TOwner : class, IScimFdoOwner
    {
        private readonly ScimDeliveryOptions _delivery;
        private readonly ScimFdoOwnerRoute _route;

        public Dispatch(
            ScimFdoOwnerRoute route,
            ScimDeliveryOptions delivery
        )
        {
            _route = route;
            _delivery = delivery;
        }

        public IScimDeliveryDispatcher Resolve(
            IServiceProvider services
        )
        {
            var writer = services.GetRequiredService<EfScimStore<TContext>>();
            var receiver = new ScimFdoOwnerReceiver<TContext>(
                writer,
                services.GetRequiredService<TOwner>(),
                services.GetRequiredService<IScimFdoTransferProtection>(),
                _route);

            return new FdoDispatcher<TContext>(
                receiver,
                new EfScimDeliveryDispatcher<TContext>(writer, _route.Profile, receiver, writer.Clock, _delivery));
        }
    }

    private sealed class FdoDispatcher<TContext> : IScimDeliveryDispatcher
        where TContext : DbContext
    {
        private readonly IScimDeliveryDispatcher _dispatcher;
        private readonly ScimFdoOwnerReceiver<TContext> _receiver;

        public FdoDispatcher(
            ScimFdoOwnerReceiver<TContext> receiver,
            IScimDeliveryDispatcher dispatcher
        )
        {
            _receiver = receiver;
            _dispatcher = dispatcher;
        }

        public async Task<ScimDeliveryProgress> DispatchAsync(
            CancellationToken cancellationToken
        )
        {
            await _receiver
                .CleanAsync(cancellationToken)
                .ConfigureAwait(false);

            return await _dispatcher
                .DispatchAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
