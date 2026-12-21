namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Registers a shared installation budget backed by the application's migrated SCIM tables.</summary>
[PublicAPI]
public static class ScimAdmissionServices
{
    /// <param name="services">The application service collection.</param>
    extension(
        IServiceCollection services
    )
    {
        /// <summary>
        ///     Shares the active-work budget among all participating hosts using this context and prefix.
        /// </summary>
        public IServiceCollection AddScimSharedAdmission<TContext>()
            where TContext : DbContext
        {
            ArgumentNullException.ThrowIfNull(services);
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<EfScimAdmissionCoordinator<TContext>>();
            services.AddSingleton<IScimAdmissionCoordinator>(sp
                => sp.GetRequiredService<EfScimAdmissionCoordinator<TContext>>());

            return services;
        }
    }
}
