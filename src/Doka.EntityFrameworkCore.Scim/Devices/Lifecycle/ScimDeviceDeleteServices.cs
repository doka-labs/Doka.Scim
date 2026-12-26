namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Registers a scoped RFC 9944 device removal policy and its delivery route.</summary>
[PublicAPI]
public static class ScimDeviceDeleteServices
{
    extension(
        IServiceCollection services
    )
    {
        /// <remarks>Register an independent backend as a keyed IScimDeviceNetworkBackend using the same target record
        /// as service key.
        /// A missing backend leaves an independent obligation blocked with its journal correlation.</remarks>
        /// <summary>Resolves device ownership and stages local effects in the provider's context. Independent effects
        /// use the existing durable dispatcher.</summary>
        public IServiceCollection AddScimDeviceDeletePolicy<TStore, TPolicy>(
            ScimDeviceDeleteTarget route,
            ScimDeliveryOptions? options = null
        )
            where TStore : DbContext
            where TPolicy : class, IScimDeviceDeletePolicy<TStore>
        {
            Validate(services, route);
            services.TryAddScoped<TPolicy>();
            services.AddScoped<IScimResourceMapping<TStore>>(sp => new ScimDeviceDeleteMapping<TStore>(
                route,
                sp.GetRequiredService<TPolicy>()
                    .StageAsync));

            return AddDelivery<TStore>(services, route, options);
        }

        /// <summary>Stages ownership changes in a distinct context enlisted in the same actual database
        /// transaction.</summary>
        public IServiceCollection AddScimSharedDeviceDeletePolicy<TStore, TLocal, TPolicy>(
            ScimDeviceDeleteTarget route,
            Action<IServiceProvider, DbConnection, DbContextOptionsBuilder<TLocal>> configureLocal,
            ScimDeliveryOptions? options = null
        )
            where TStore : DbContext
            where TLocal : DbContext
            where TPolicy : class, IScimDeviceDeletePolicy<TLocal>
        {
            Validate(services, route);
            ArgumentNullException.ThrowIfNull(configureLocal);
            services.TryAddScoped<TPolicy>();
            services.AddScoped<IScimResourceMapping<TStore>>(sp => new ScimDeviceDeleteMapping<TStore>(
                route,
                (store, intent, cancellationToken) => ScimSharedTransactionMapping.ExecuteAsync(
                    store,
                    ScimSharedTransactionMapping.CreateContextFactory(sp, configureLocal),
                    (local, stageCancellationToken) => sp
                        .GetRequiredService<TPolicy>()
                        .StageAsync(local, intent, stageCancellationToken),
                    cancellationToken)));

            return AddDelivery<TStore>(services, route, options);
        }
    }

    private static void Validate(
        IServiceCollection services,
        ScimDeviceDeleteTarget route
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(route);
        ArgumentException.ThrowIfNullOrWhiteSpace(route.Tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(route.Source);
        ArgumentException.ThrowIfNullOrWhiteSpace(route.Service);
        ArgumentException.ThrowIfNullOrWhiteSpace(route.Target);
        ArgumentException.ThrowIfNullOrWhiteSpace(route.Mapping);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(route.Generation);
    }

    private static IServiceCollection AddDelivery<TStore>(
        IServiceCollection services,
        ScimDeviceDeleteTarget target,
        ScimDeliveryOptions? options
    )
        where TStore : DbContext
    {
        options ??= new ScimDeliveryOptions();
        options.Validate();
        services.AddSingleton<IScimDeliveryRegistration>(new Registration<TStore>(target, options));

        return services;
    }

    private sealed class Registration<TStore> : IScimDeliveryRegistration
        where TStore : DbContext
    {
        private readonly ScimDeliveryOptions _options;
        private readonly ScimDeviceDeleteTarget _target;

        public Registration(
            ScimDeviceDeleteTarget target,
            ScimDeliveryOptions options
        )
        {
            _target = target;
            _options = options;
        }

        public IScimDeliveryDispatcher Resolve(
            IServiceProvider services
        )
        {
            var backend = services.GetKeyedService<IScimDeviceNetworkBackend>(_target);

            return new EfScimDeliveryDispatcher<TStore>(
                services.GetRequiredService<EfScimStore<TStore>>(),
                ScimDeviceDeleteMapping<TStore>.Route(_target),
                new Receiver(_target, backend),
                services.GetRequiredService<TimeProvider>(),
                _options,

                // WHY: A host backend may additionally implement the recovery contract; no type in this
                // solution does.
                // ReSharper disable once SuspiciousTypeConversion.Global
                backend as IScimTargetRecovery,
                services.GetService<IScimIncidentSink>());
        }
    }

    private sealed class Receiver : IScimTargetReceiver
    {
        private readonly IScimDeviceNetworkBackend? _backend;
        private readonly ScimDeviceDeleteTarget _target;

        public Receiver(
            ScimDeviceDeleteTarget target,
            IScimDeviceNetworkBackend? backend
        )
        {
            _target = target;
            _backend = backend;
        }

        public bool CanRepeatUnknown => _backend?.CanRepeatUnknown == true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            _backend is not null
            && operation.Deleted
            && operation.Tenant == _target.Tenant
            && operation.Source == _target.Source
            && operation.Generation == _target.Generation
            && operation.Mapping == _target.Mapping
            && operation.Target == _target.Target
            && operation.ResourceType == _target.ResourceType
            && fields.Count == 4
            && fields
                .ToHashSet(StringComparer.Ordinal)
                .SetEquals(["service", "binding", "revision", "evidence"]));

        public async Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            var job = new ScimDeviceWithdrawal(
                operation,
                values
                    .GetProperty("service")
                    .GetRequiredString(),
                values
                    .GetProperty("binding")
                    .GetGuid(),
                values
                    .GetProperty("revision")
                    .GetInt64(),
                values
                    .GetProperty("evidence")
                    .GetGuid()) { ResourceEndpoint = _target.ResourceEndpoint };

            if (_backend is null
                || job.Service != _target.Service
                || job.BindingId == Guid.Empty
                || job.BindingRevision <= 0
                || job.PolicyEvidence == Guid.Empty
                || !await _backend
                    .IsCurrentAsync(job, cancellationToken)
                    .ConfigureAwait(false))
            {
                return new ScimTargetResult(ScimTargetOutcome.Permanent);
            }

            var proof = await _backend
                .WithdrawAsync(job, cancellationToken)
                .ConfigureAwait(false);

            return proof?.Withdrawal == job && proof.EvidenceId != Guid.Empty
                ? new ScimTargetResult(ScimTargetOutcome.Confirmed) { EvidenceId = proof.EvidenceId }
                : new ScimTargetResult(ScimTargetOutcome.Unknown);
        }
    }
}
