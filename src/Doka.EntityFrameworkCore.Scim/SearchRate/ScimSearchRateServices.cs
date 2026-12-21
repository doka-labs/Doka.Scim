namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Registers a qualified independent budget repository for an explicitly configured emergency domain.
/// </summary>
[PublicAPI]
public static class ScimSearchRateServices
{
    /// <param name="services">The application service collection.</param>
    extension(
        IServiceCollection services
    )
    {
        /// <summary>
        ///     Uses the supplied host context registration and migrated SCIM tables for the named rate repository.
        /// </summary>
        public IServiceCollection AddScimSearchRateStorage<TContext>(
            string serviceKey
        )
            where TContext : DbContext
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentException.ThrowIfNullOrWhiteSpace(serviceKey);
            services.AddKeyedSingleton<IScimSearchRateStorage, EfScimSearchRateStorage<TContext>>(serviceKey);

            return services;
        }
    }
}
