namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Registers the configured provider extensions on a host-owned internal EF service collection.</summary>
internal static class ScimProviderServices
{
    /// <summary>
    /// Applies the services of every configured extension except the SCIM store itself, such as the database provider,
    /// the membership graph and the SCIM engine rules, as a host that owns its internal EF provider must.
    /// </summary>
    internal static IServiceCollection AddConfiguredProvider(
        this IServiceCollection services,
        DbContextOptions options
    )
    {
        foreach (var extension in options.Extensions.Where(extension => extension is not ScimStoreOptions))
        {
            extension.ApplyServices(services);
        }

        return services;
    }
}
