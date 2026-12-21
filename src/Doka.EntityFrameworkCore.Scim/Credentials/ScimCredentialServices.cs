namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Registers source-scoped credential processing with a qualified host Argon2id implementation.</summary>
[PublicAPI]
public static class ScimCredentialServices
{
    internal static void AddDefaultPasswordProcessing(
        IServiceCollection services
    )
    {
        services.TryAddSingleton<IScimPasswordCryptography, ScimArgon2id>();
        AddServices(services);
    }

    extension(
        IServiceCollection services
    )
    {
        /// <summary>Overrides the default Argon2id implementation with an explicitly chosen host
        /// implementation.</summary>
        /// <remarks>Activate the resolved credential processor in the host policy lifecycle before accepting
        /// assignments.</remarks>
        public IServiceCollection AddScimPasswordProcessing<TCryptography>()
            where TCryptography : class, IScimPasswordCryptography
        {
            ArgumentNullException.ThrowIfNull(services);
            services.Replace(ServiceDescriptor.Singleton<IScimPasswordCryptography, TCryptography>());
            AddServices(services);

            return services;
        }
    }

    private static void AddServices(
        IServiceCollection services
    )
    {
        services.TryAddSingleton<ScimPasswordPreparation>();
        services.TryAddSingleton<IScimPasswordAssignmentPolicy, ScimOfflinePasswordPolicy>();
        services.TryAddSingleton<ScimKdfCapacity>();
        services.TryAddScoped<ScimCredentialProcessor>();
    }
}
