namespace Doka.AspNetCore.Scim.Delivery;

/// <summary>Runs registered application-outbox targets with a fresh scope per attempt.</summary>
[PublicAPI]
public static class ScimDeliveryHosting
{
    /// <param name="services">The service collection of the host.</param>
    extension(
        IServiceCollection services
    )
    {
        /// <summary>
        ///     Installs the normal dispatcher for durable target mappings, including automatic cleanup and crash
        ///     recovery.
        /// </summary>
        public IServiceCollection AddScimDeliveryWorker(
            TimeSpan? idleInterval = null
        )
        {
            ArgumentNullException.ThrowIfNull(services);
            var interval = idleInterval ?? TimeSpan.FromSeconds(1);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton(new ScimDeliveryPoll(interval));
            services.TryAddSingleton(new ScimDeliveryWorkerOptions());

            return services.AddHostedService<ScimDeliveryWorker>();
        }
    }
}
