namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Builds and registers the channels that test hosts declare.</summary>
internal static class ScimTestChannels
{
    /// <summary>Every operation a channel can list.</summary>
    internal const ScimChannelOperations All = ScimChannelOperations.Read
        | ScimChannelOperations.Create
        | ScimChannelOperations.Replace
        | ScimChannelOperations.Patch
        | ScimChannelOperations.Delete
        | ScimChannelOperations.Bulk;

    private static readonly ConditionalWeakTable<ScimResourceCatalog, ServiceProvider> s_services = new();

    /// <param name="services">The services of the test host.</param>
    extension(
        IServiceCollection services
    )
    {
        /// <summary>
        ///     Registers one channel per tenant with every operation and every field of the catalog, and maps each
        ///     caller to the channel of the tenant <paramref name="tenantOf" /> names.
        /// </summary>
        /// <param name="catalog">The catalog with the resource type instances the host mounts.</param>
        /// <param name="tenantOf">Names the tenant of a caller, as the host's resolvers bind it.</param>
        /// <param name="tenants">Every tenant the host's resolvers bind a caller to.</param>
        internal IServiceCollection AddScimTestChannels(
            ScimResourceCatalog catalog,
            Func<ClaimsPrincipal, string?> tenantOf,
            params string[] tenants
        ) => services.AddScimTestChannels([catalog], tenantOf, tenants);

        /// <summary>
        ///     Registers one channel per tenant with every operation and every field for each catalog a host mounts on
        ///     its route groups, and maps each caller to the channel of its tenant.
        /// </summary>
        internal IServiceCollection AddScimTestChannels(
            IEnumerable<ScimResourceCatalog> catalogs,
            Func<ClaimsPrincipal, string?> tenantOf,
            params string[] tenants
        )
        {
            foreach (var catalog in catalogs)
            {
                services.AddScimChannels(
                    catalog,
                    channels =>
                    {
                        foreach (var channel in PerTenant(tenants, catalog, Full))
                        {
                            channels.Add(channel);
                        }
                    });
            }

            services.AddSingleton<IScimChannelResolver>(new TenantChannels(tenantOf));

            return services;
        }

        /// <summary>
        ///     Registers one channel with every operation and every field for the single tenant of a host.
        /// </summary>
        internal IServiceCollection AddScimTestChannels(
            ScimResourceCatalog catalog,
            string tenant
        ) => services.AddScimTestChannels(catalog, _ => tenant, tenant);

        /// <summary>
        ///     Registers one channel with every operation and every field per compatibility profile for the single
        ///     tenant of a host, and maps each caller to the channel of the profile <paramref name="profileOf" />
        /// names.
        /// </summary>
        internal void AddScimTestProfileChannels(
            ScimResourceCatalog catalog,
            string tenant,
            Func<ClaimsPrincipal, ScimCompatibilityProfile> profileOf
        ) => services.AddScimTestProfileChannels([catalog], _ => tenant, profileOf, tenant);

        /// <summary>
        ///     Registers one channel per tenant and compatibility profile with every operation and every field for each
        ///     catalog a host mounts, and maps each caller to the channel of its tenant and of the profile
        /// <paramref name="profileOf" /> names. The channel of the default profile carries the tenant's name.
        /// </summary>
        internal void AddScimTestProfileChannels(
            IEnumerable<ScimResourceCatalog> catalogs,
            Func<ClaimsPrincipal, string?> tenantOf,
            Func<ClaimsPrincipal, ScimCompatibilityProfile> profileOf,
            params string[] tenants
        )
        {
            foreach (var catalog in catalogs)
            {
                services.AddScimChannels(
                    catalog,
                    channels =>
                    {
                        foreach (var tenant in tenants)
                        {
                            foreach (var profile in Enum.GetValues<ScimCompatibilityProfile>())
                            {
                                channels.Add(
                                    new ScimChannel(
                                        ProfileChannel(tenant, profile),
                                        ScimChannelKind.Scim,
                                        All,
                                        [],
                                        catalog
                                            .ResourceTypes
                                            .Select(Full)
                                            .ToList())
                                    {
                                        TenantId = tenant,
                                        CompatibilityProfile = profile,
                                    });
                            }
                        }
                    });
            }

            services.AddSingleton<IScimChannelResolver>(
                new TenantChannels(caller => tenantOf(caller) is { } tenant
                    ? ProfileChannel(tenant, profileOf(caller))
                    : null));
        }

        /// <summary>
        ///     Keeps every registered channel, but the channels of <paramref name="profile" /> no longer select it, as
        ///     after a change of the host configuration.
        /// </summary>
        internal void WithdrawScimTestProfile(
            ScimCompatibilityProfile profile
        ) => services.PostConfigure<ScimChannelConfiguration>(configuration =>
        {
            for (var index = 0; index < configuration.Entries.Count; index++)
            {
                var (catalog, channel) = configuration.Entries[index];
                if (channel.CompatibilityProfile != profile)
                {
                    continue;
                }

                var changed = new ScimChannel(
                    channel.Id,
                    channel.Kind,
                    channel.Operations,
                    channel.CallerMatches,
                    channel.Grants) { TenantId = channel.TenantId };

                configuration.Entries[index] = (catalog, changed);
            }
        });
    }

    private static string ProfileChannel(
        string tenant,
        ScimCompatibilityProfile profile
    ) => profile == ScimCompatibilityProfile.Default
        ? tenant
        : tenant
        + "-"
        + profile
            .ToString()
            .ToLowerInvariant();

    /// <summary>
    ///     Gets the channel services of a transport-free operation: one channel for the tenant with every operation
    ///     and every field of the catalog. The services are built once per catalog.
    /// </summary>
    internal static IServiceProvider ServicesFor(
        ScimResourceCatalog catalog,
        string tenant
    ) => s_services.GetValue(
        catalog,
        _ => new ServiceCollection()
            .AddLogging()
            .AddScimTestChannels(catalog, tenant)
            .BuildServiceProvider());

    /// <summary>Gets whether a service belongs to the channels rather than to the host's operation scope.</summary>
    internal static bool IsChannelService(
        Type serviceType
    ) => serviceType == typeof(ScimChannelRegistry) || serviceType == typeof(IScimChannelResolver);

    /// <summary>Grants reading every attribute of the type and writing every attribute that is not readOnly.</summary>
    internal static ScimChannelResourceGrant Full(
        ScimResourceTypeDefinition type
    ) => Except(type, _ => false, _ => false);

    /// <summary>
    ///     Grants every attribute of the type like <see cref="Full" />, without the paths the predicates exclude
    ///     from reading or writing.
    /// </summary>
    /// <remarks>
    ///     WHY: Test hosts declare further channels of a tenant next to its full channel, and the start requires a
    ///     rank from every writer of a shared field. Each written path therefore carries rank 0, so that the last
    ///     writer wins as it would without ranks.
    /// </remarks>
    internal static ScimChannelResourceGrant Except(
        ScimResourceTypeDefinition type,
        Func<string, bool> notReadable,
        Func<string, bool> notWritable
    )
    {
        var fields = Fields(type)
            .ToList();

        var writes = fields
            .Where(field => !field.ReadOnly && !notWritable(field.Path))
            .Select(field => field.Path)
            .ToList();

        return new ScimChannelResourceGrant(
            type.Name,
            fields
                .Where(field => !notReadable(field.Path))
                .Select(field => field.Path)
                .ToList(),
            writes,
            writes.ToDictionary(path => path, _ => 0, StringComparer.Ordinal));
    }

    /// <summary>Declares one channel per tenant with every operation and the grant of each mounted type.</summary>
    internal static IEnumerable<ScimChannel> PerTenant(
        IEnumerable<string> tenants,
        ScimResourceCatalog catalog,
        Func<ScimResourceTypeDefinition, ScimChannelResourceGrant> grant
    ) => tenants
        .Select(tenant => new ScimChannel(
            tenant,
            ScimChannelKind.Scim,
            All,
            [],
            catalog
                .ResourceTypes
                .Select(grant)
                .ToList())
        {
            TenantId = tenant,
        })
        .ToList();

    private static IEnumerable<(string Path, bool ReadOnly)> Fields(
        ScimResourceTypeDefinition type
    )
    {
        foreach (var attribute in type.BaseSchema.Attributes)
        {
            yield return (attribute.Name, attribute.Mutability == ScimMutability.ReadOnly);
        }

        if (type.TryResolveAttribute(null, ScimAttributeNames.ExternalId, null, out var external)
            && type.BaseSchema.Attributes.All(attribute => attribute.Name != external.Name))
        {
            yield return (external.Name, false);
        }

        foreach (var extension in type.Extensions)
        {
            foreach (var attribute in extension.Schema.Attributes)
            {
                yield return (extension.Schema.Id + ":" + attribute.Name,
                    attribute.Mutability == ScimMutability.ReadOnly);
            }

            foreach (var method in ScimDeviceSchemas.BlePairingMethods)
            {
                if (!ScimDeviceSchemas.TryGetBlePairingMethod(extension.Schema, method.Id, out var pairing))
                {
                    continue;
                }

                foreach (var attribute in pairing.Attributes)
                {
                    yield return (pairing.Id + ":" + attribute.Name, attribute.Mutability == ScimMutability.ReadOnly);
                }
            }
        }
    }

    /// <summary>Maps a caller to the channel of its tenant.</summary>
    private sealed class TenantChannels : IScimChannelResolver
    {
        private readonly Func<ClaimsPrincipal, string?> _tenantOf;

        internal TenantChannels(
            Func<ClaimsPrincipal, string?> tenantOf
        )
        {
            _tenantOf = tenantOf;
        }

        public string? ResolveChannelId(
            ClaimsPrincipal caller
        ) => _tenantOf(caller);
    }
}
