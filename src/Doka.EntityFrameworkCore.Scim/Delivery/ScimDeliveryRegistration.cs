namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Registers a durable resource-to-target mapping and its recipient-specific scoped dispatcher.</summary>
[PublicAPI]
public static class ScimDeliveryRegistration
{
    extension(
        IServiceCollection services
    )
    {
        /// <summary>Enqueues this target with the SCIM transaction and registers the corresponding scheduler work
        /// item.</summary>
        public IServiceCollection AddScimTargetDelivery<TContext, TReceiver>(
            ScimDeliveryProfile profile,
            ScimDeliveryOptions? options = null
        )
            where TContext : DbContext
            where TReceiver : class, IScimTargetReceiver
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(profile);
            options ??= new ScimDeliveryOptions();
            options.Validate();
            services.TryAddScoped<TReceiver>();
            services.AddSingleton(new TargetProfile<TContext>(profile));
            services.AddSingleton<IScimResourceMapping<TContext>>(provider => new ScimDeliveryMapping<TContext>(
                profile,
                provider
                    .GetServices<TargetProfile<TContext>>()
                    .Select(binding => binding.Profile)));

            services.AddSingleton<IScimDeliveryRegistration>(new Registration<TContext, TReceiver>(profile, options));

            return services;
        }
    }

    private sealed record TargetProfile<TContext>(ScimDeliveryProfile Profile)
        where TContext : DbContext;

    private sealed class Registration<TContext, TReceiver> : IScimDeliveryRegistration
        where TContext : DbContext
        where TReceiver : class, IScimTargetReceiver
    {
        private readonly ScimDeliveryOptions _options;
        private readonly ScimDeliveryProfile _profile;

        public Registration(
            ScimDeliveryProfile profile,
            ScimDeliveryOptions options
        )
        {
            _profile = profile;
            _options = options;
        }

        public IScimDeliveryDispatcher Resolve(
            IServiceProvider services
        ) => new EfScimDeliveryDispatcher<TContext>(
            services.GetRequiredService<EfScimStore<TContext>>(),
            _profile,
            services.GetRequiredService<TReceiver>(),
            services.GetRequiredService<TimeProvider>(),
            _options,
            notices: services.GetService<IScimIncidentSink>());
    }
}
