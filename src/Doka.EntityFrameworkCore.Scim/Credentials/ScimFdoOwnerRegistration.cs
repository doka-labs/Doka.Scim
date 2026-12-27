namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Integrates a qualified FDO owner with the source transaction and the ordinary outbox dispatcher.</summary>
[PublicAPI]
public static class ScimFdoOwnerRegistration
{
    extension(
        IServiceCollection services
    )
    {
        /// <summary>
        ///     Adds one host-authorized FDO owner binding using the generic ordered delivery infrastructure. An owner
        ///     that also implements <see cref="IScimTargetRecovery" /> is asked to repair a transfer past its maximum
        ///     age when <see cref="ScimDeliveryOptions.AutomaticRecovery" /> is set. Every other blocked transfer waits
        ///     for the authorized request of an administrator.
        /// </summary>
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
            services.AddSingleton(new Route(typeof(TContext), route, delivery.PolicyRevision));
            services.TryAddScoped<TOwner>();
            services.TryAddScoped<IScimFdoVoucherProcessor, OwnerStage>();
            services.AddSingleton<IScimResourceMapping<TContext>>(new FdoMapping<TContext>(route));
            services.AddSingleton<IScimDeliveryRegistration>(new Dispatch<TContext, TOwner>(route, delivery));

            return services;
        }
    }

    /// <summary>
    ///     Withdraws the open transfer of a voucher and erases its copy in the same commit that takes the voucher from
    ///     its device. A voucher that was processed without a transfer has no copy.
    /// </summary>
    internal static async Task WithdrawVoucherAsync(
        DbContext context,
        ScimCreateSession session,
        ScimResourceRecord resource,
        string assignmentId,
        CancellationToken cancellationToken
    )
    {
        // WHY: The Device decides, not a registered route: its copy is erased even when the route is gone.
        var transfer = await context
            .Set<ScimFdoTransferRecord>()
            .AsTracking()
            .SingleOrDefaultAsync(
                row => row.OperationId == assignmentId
                    && row.Tenant == resource.TenantId
                    && row.Source == resource.SourceId
                    && row.ResourceId == resource.Id,
                cancellationToken)
            .ConfigureAwait(false);

        if (transfer is null
            || transfer.EndedTicks.HasValue)
        {
            return;
        }

        transfer.Withdrawn = true;
        transfer.Erase(ScimFdoTransferReasons.Withdrawn);
        transfer.Revision++;
        session.Approve(context.Entry(transfer));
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
        ScimFdoOwnerRoute Value,
        string PolicyRevision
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
            var (_, route, policy) = _routes.Single(binding
                => binding.ContextType == writerType && binding.Value.Matches(scope, type));

            var session = context.GetService<ScimCreateSession>();
            if (context.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException("The selected FDO owner requires the source transaction.");
            }

            var accepted = _clock.GetUtcNow();
            var message = new ScimFdoTransferRecord
            {
                OperationId = session.OperationId,
                Source = scope.SourceId,
                Tenant = scope.TenantId,
                Actor = scope.ActorId,
                ResourceId = resourceId,
                Owner = route.Profile.Target,
                Mapping = route.Profile.Mapping,
                Pipeline = route.Pipeline,
                Generation = route.Profile.Generation,
                AcceptedTicks = accepted.UtcTicks,
                PolicyRevision = policy,
                ExpiresTicks = accepted.Add(route.TransferLifetime)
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
            ScimResourceChange change,
            CancellationToken cancellationToken
        )
        {
            if (!_route.Matches(scope, change.Type))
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
                    && entry.Entity.Pipeline == _route.Pipeline
                    && entry.Entity.Generation == _route.Profile.Generation);

            return transfer
                ? _mapping.StageAsync(context, scope, change, cancellationToken)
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
            IScimFdoOwner owner = services.GetRequiredService<TOwner>();
            var receiver = new ScimFdoOwnerReceiver<TContext>(
                writer,
                owner,
                services.GetRequiredService<IScimFdoTransferProtection>(),
                _route);

            return new EfScimDeliveryDispatcher<TContext>(
                writer,
                ScimDeliveryRoute.From(_route.Profile),
                receiver,
                writer.Clock,
                _delivery,
                owner as IScimTargetRecovery,
                services.GetService<IScimIncidentSink>(),
                receiver.CleanAsync,
                receiver.WithdrawnOperations);
        }
    }
}
