namespace Doka.EntityFrameworkCore.Scim;

// WHY: These extensions take three receivers. With one extension block per receiver in this type, CA1708 reports a
// case-only name conflict between the compiler-generated block members, so the type keeps the classic syntax.
/// <summary>Integrates the SCIM store into a relational host context.</summary>
[PublicAPI]
public static class ScimStoreExtensions
{
    /// <summary>Adds the SCIM store with its default table names and preserves the typed builder.</summary>

    // WHY: A second receiver type in extension blocks of this type raises CA1708; see the type comment.
    // ReSharper disable once ConvertToExtensionBlock
    public static DbContextOptionsBuilder<TContext> UseScimStore<TContext>(
        this DbContextOptionsBuilder<TContext> builder
    )
        where TContext : DbContext => builder.UseScimStore(string.Empty);

    /// <summary>Adds the SCIM store while preserving the strongly typed host options builder.</summary>
    public static DbContextOptionsBuilder<TContext> UseScimStore<TContext>(
        this DbContextOptionsBuilder<TContext> builder,
        string tablePrefix
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ((DbContextOptionsBuilder)builder).UseScimStore(tablePrefix);

        return builder;
    }

    /// <summary>Adds the SCIM model with its default table names.</summary>

    // WHY: A second receiver type in extension blocks of this type raises CA1708; see the type comment.
    // ReSharper disable once ConvertToExtensionBlock
    public static DbContextOptionsBuilder UseScimStore(
        this DbContextOptionsBuilder builder
    ) => builder.UseScimStore(string.Empty);

    /// <summary>
    ///     Adds the SCIM model to the configured context. Runtime and design time use the same fixed prefix.
    /// </summary>
    public static DbContextOptionsBuilder UseScimStore(
        this DbContextOptionsBuilder builder,
        string tablePrefix
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(tablePrefix);
        if (tablePrefix.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("A table prefix cannot contain a null character.", nameof(tablePrefix));
        }

        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new ScimStoreOptions(tablePrefix));

        return builder;
    }

    /// <summary>Selects the order of case-exact strings while preserving the strongly typed options builder.</summary>
    /// <inheritdoc cref="UseScimTextOrder(DbContextOptionsBuilder, ScimTextOrder)" />
    public static DbContextOptionsBuilder<TContext> UseScimTextOrder<TContext>(
        this DbContextOptionsBuilder<TContext> builder,
        ScimTextOrder order
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ((DbContextOptionsBuilder)builder).UseScimTextOrder(order);

        return builder;
    }

    /// <summary>Selects how the store sorts and range-compares case-exact strings and references.</summary>
    /// <remarks>
    ///     The first write fixes the order for the whole database. Another order needs
    /// <see cref="EfScimStore{TContext}.RebuildTextOrderAsync" />; until then searches and writes answer HTTP 503.
    /// </remarks>
    /// <param name="builder">The options builder of the application's context.</param>
    /// <param name="order">The order; a context without this call uses <see cref="ScimTextOrder.CodePoint" />.</param>
    /// <returns>The same options builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The order is not a declared value.</exception>
    public static DbContextOptionsBuilder UseScimTextOrder(
        this DbContextOptionsBuilder builder,
        ScimTextOrder order
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!Enum.IsDefined(order))
        {
            throw new ArgumentOutOfRangeException(nameof(order));
        }

        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new ScimTextOrderOptions(order));

        return builder;
    }

    /// <summary>
    ///     Resolves the shared-context SCIM write service against the application's scoped context and name
    ///     preparation.
    /// </summary>

    // WHY: A second receiver type in extension blocks of this type raises CA1708; see the type comment.
    // ReSharper disable once ConvertToExtensionBlock
    public static IServiceCollection AddScimResourceStore<TContext>(
        this IServiceCollection services,
        string? tablePrefix = null
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        services.ConfigureDbContext<TContext>(options =>
        {
            var configured = options.Options.FindExtension<ScimStoreOptions>();
            if (configured is null)
            {
                options.UseScimStore(tablePrefix ?? string.Empty);
            }
            else if (tablePrefix is not null
                && !string.Equals(configured.Binding.Prefix, tablePrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The configured SCIM store prefixes disagree.");
            }
        });

        ScimCredentialServices.AddDefaultPasswordProcessing(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>();
        services.TryAddScoped(EfScimStore<TContext>.Create);
        services.TryAddScoped<EfScimEntraProfiles<TContext>>();
        services.TryAddScoped<IScimEntraProfileVerifier>(provider
            => provider.GetRequiredService<EfScimEntraProfiles<TContext>>());

        services.TryAddScoped<EfScimManagementRecovery<TContext>>();
        services.TryAddScoped<ScimDeviceAdministration<TContext>>();
        services.TryAddScoped<IScimDeviceGrantRevision>(provider
            => provider.GetRequiredService<ScimDeviceAdministration<TContext>>());

        services.TryAddSingleton<ScimJournalPolicy>();
        services.TryAddScoped<ScimDeviceCredentialStore>();
        services.TryAddScoped<IScimRepresentationDisclosure>(sp => sp.GetRequiredService<ScimDeviceCredentialStore>());
        services.TryAddScoped<EfScimJournal<TContext>>();
        services.TryAddScoped<IScimJournal>(p => p.GetRequiredService<EfScimJournal<TContext>>());
        services.TryAddScoped<IScimJournalMaintenance>(p => p.GetRequiredService<EfScimJournal<TContext>>());
        services.TryAddScoped<IScimAsyncStore, EfScimAsyncStore<TContext>>();
        services.TryAddScoped<IScimSetStore, EfScimSetStore<TContext>>();
        services.TryAddScoped<IScimSetTerminationStore, EfScimSetProcessing<TContext>>();
        services.TryAddScoped<IScimSetProcessingStore, EfScimSetProcessing<TContext>>();
        services.TryAddScoped<IScimPushStore, EfScimPushStore<TContext>>();
        services.TryAddScoped<IScimSetInspectionStore, EfScimSetInspection<TContext>>();
        services.TryAddSingleton<IScimSearchRateStorage, EfScimSearchRateStorage<TContext>>();
        services.TryAddScoped<EfScimCursorStateStore<TContext>>();
        services.TryAddScoped<IScimCursorStateStore>(provider
            => provider.GetRequiredService<EfScimCursorStateStore<TContext>>());

        services.TryAddScoped<IScimCursorAuthorization>(provider
            => provider.GetRequiredService<EfScimCursorStateStore<TContext>>());

        services.TryAddScoped<IScimCursorMaintenance>(provider
            => provider.GetRequiredService<EfScimCursorStateStore<TContext>>());

        services.TryAddScoped<IScimIdempotencyStore, EfScimIdempotencyStore<TContext>>();
        services.TryAddScoped(EfScimIdentitySearch<TContext>.Create);
        services.TryAddScoped<IScimIdentitySearch>(provider
            => provider.GetRequiredService<EfScimIdentitySearch<TContext>>());

        services.TryAddScoped<IScimMultiResourceSearch>(provider
            => provider.GetRequiredService<EfScimIdentitySearch<TContext>>());

        services.TryAddScoped<IScimResourceStore>(provider => provider.GetRequiredService<EfScimStore<TContext>>());
        services.TryAddScoped<IScimResourceService>(provider => provider.GetRequiredService<EfScimStore<TContext>>());
        services.TryAddScoped<IScimMemberCarrierStore>(provider
            => provider.GetRequiredService<EfScimStore<TContext>>());

        services.TryAddScoped<IScimSubjectCreationStore>(provider
            => provider.GetRequiredService<EfScimStore<TContext>>());

        services.TryAddScoped<IScimFieldOriginLookup, EfScimFieldOriginLookup<TContext>>();
        services.TryAddScoped<IScimResourceRevisionLookup, EfScimResourceRevisionLookup<TContext>>();

        return services;
    }

    /// <summary>
    ///     Registers SCIM conventions in a host-managed EF internal service provider bound to one prefix.
    /// </summary>
    /// <remarks>
    ///     The services of the EF provider and of the database adapter are not included; a context refuses a provider
    ///     that lacks the ones its adapter needs. <see cref="AddScimStoreServicesFromOptions" /> registers all of them.
    /// </remarks>
    public static IServiceCollection AddScimStoreServices(
        this IServiceCollection services,
        string tablePrefix = ""
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(tablePrefix);
        services.AddSingleton(new ScimFixedServicePrefix(tablePrefix));
        AddInternalServices(services);

        return services;
    }

    /// <summary>
    ///     Registers the configured provider, its EF extensions and the SCIM prefix on a host-owned internal EF service
    ///     collection.
    /// </summary>
    public static IServiceCollection AddScimStoreServicesFromOptions(
        this IServiceCollection services,
        DbContextOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        var scim = options.FindExtension<ScimStoreOptions>()
            ?? throw new ArgumentException("The EF options must include the SCIM store.", nameof(options));

        foreach (var extension in options.Extensions)
        {
            extension.ApplyServices(services);
        }

        services.AddSingleton(new ScimFixedServicePrefix(scim.Binding.Prefix));

        return services;
    }

    internal static void AddInternalServices(
        IServiceCollection services
    )
    {
        services.TryAddScoped(provider =>
        {
            var options = provider.GetRequiredService<IDbContextOptions>();
            var configured = options.FindExtension<ScimStoreOptions>()
                ?? throw new InvalidOperationException("The SCIM context binding is missing.");

            configured.Validate(options);

            return configured.Binding;
        });

        ScimModelCache.Configure(services);
        services.TryAddScoped<ScimCreateSession>();
        services.AddScoped<IResettableService>(provider => provider.GetRequiredService<ScimCreateSession>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConventionSetPlugin, ScimFinalModelConvention>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IMethodCallTranslatorPlugin, ScimRelationalHashTranslation>());

        services.TryAddEnumerable(ServiceDescriptor.Scoped<IInterceptor, ScimServerCheckInterceptor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IInterceptor, ScimReservationInterceptor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IInterceptor, ScimReservationCommandInterceptor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IInterceptor, ScimCreateTransactionInterceptor>());
    }
}
