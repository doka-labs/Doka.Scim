namespace Doka.AspNetCore.Scim;

/// <summary>Maps the configured provider below the host's SCIM route prefix.</summary>
[PublicAPI]
public static class ScimProviderExtensions
{
    // WHY: The members extend two receiver types. Two extension blocks in one class raise CA1708 with the
    // current code analyzers, and the public class keeps its name, so these members keep the classic syntax.

    /// <summary>
    ///     Registers what the complete provider needs besides the store and the channels: data protection
    ///     with the services that seal stored credentials, the delivery, journal and status override workers,
    ///     asynchronous execution and security event publication, transport, push and recovery.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <see cref="MapScimProvider" /> refuses to map the provider on a host that did not call this method.
    ///     </para>
    ///     <para>
    ///         Asynchronous execution and each part of security event handling become active once the host
    ///         registers the contracts they need: <see cref="IScimAsyncAuthority" />,
    /// <see cref="IScimPublicationSubscriptions" />, <see cref="IScimSetFeedAuthority" />,
    /// <see cref="IScimPushFeedDirectory" /> and <see cref="IScimPublicationCorrectionAuthority" />. The host
    ///         configures or switches them off by registering <see cref="ScimAsyncOptions" /> or
    /// <see cref="ScimSetTransportOptions" />, before or after this call. Workers of an inactive capability
    ///         stay idle. <see cref="ScimProviderDiagnostics.Inspect" /> reports the state of each capability.
    ///     </para>
    /// </remarks>
    public static IServiceCollection AddScimProvider(
        this IServiceCollection services
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddDataProtection();
        services.TryAddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
        services.TryAddSingleton<IScimCustomAttributeProtection, ScimCustomAttributeProtection>();
        services.TryAddSingleton<IScimFdoTransferProtection, ScimFdoTransferProtection>();
        services.TryAddSingleton<IScimIndexKeyProtection, ScimIndexKeyProtection>();
        services.AddScimDeliveryWorker();
        services.AddScimJournalMaintenance();
        services.AddHostedService<ScimAccountMaintenanceWorker>();
        services.TryAddSingleton<ScimProviderServices>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(static provider => new ScimFeatureActivation(provider));
        services.TryAddSingleton<ScimMountedDiscovery>();
        AddAsync(services);
        AddEvents(services);

        return services;
    }

    // WHY: An options instance the host registers itself, before or after AddScimProvider, takes precedence:
    // TryAdd keeps an earlier one and the container resolves the last registration of a service.
    private static void AddAsync(
        IServiceCollection services
    )
    {
        services.TryAddSingleton(new ScimAsyncOptions());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter>(new ScimAsyncReceptionFilter()));
        services.AddHostedService<ScimAsyncWorker>();
    }

    private static void AddEvents(
        IServiceCollection services
    )
    {
        services.TryAddSingleton(new ScimSetTransportOptions());

        // WHY: These services need contracts that only a host with event feeds registers. ASP.NET Core validates type
        // registrations when it builds a Development host, so a type registration would stop every other host. A
        // factory is resolved on first use and reports the missing contract there.
        // https://learn.microsoft.com/dotnet/api/microsoft.extensions.dependencyinjection.serviceprovideroptions
        services.TryAddScoped(static provider => ActivatorUtilities.CreateInstance<ScimSetFeedService>(provider));
        services.TryAddScoped(static provider => ActivatorUtilities.CreateInstance<ScimSetTransport>(provider));
        services.TryAddScoped(static provider => ActivatorUtilities.CreateInstance<ScimPublicationRecovery>(provider));

        // WHY: RFC 8935 section 5.3 and RFC 8936 section 4.3 require the RFC 7525 rules for TLS, which rule out SSL
        // and advise against TLS 1.0 and 1.1 that the platform default could still negotiate. The client therefore
        // offers exactly the versions that the SET endpoints accept, and the platform checks the peer certificate.
        // https://www.rfc-editor.org/rfc/rfc7525#section-3.1.1
        services
            .AddHttpClient(ScimSetTransport.Client, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            });

        services.TryAddEnumerable(ServiceDescriptor.Scoped<IScimPublicationPreparer, ScimCommittedEventPreparer>());
        services.AddHostedService<ScimSetRetention>();
        services.AddHostedService<ScimPushWorker>();
        services.AddHostedService<ScimPublicationRecoveryWorker>();
    }

    /// <summary>Maps discovery, resource operations, searches, Bulk and asynchronous result retrieval.</summary>
    /// <remarks>
    ///     <para>
    ///         The provider owns the route group: a path below it that neither the provider nor the host maps is
    ///         answered with status 404 and a SCIM error. Entry points that map a single feature leave such paths
    ///         to the host.
    ///     </para>
    ///     <para>
    ///         Every route requires a direct TLS 1.2 or 1.3 handshake or the positive verification of a registered
    /// <see cref="IScimProxyTransportAuthority" />, and answers any other transport with status 403 and a
    ///         SCIM error. Without <c>UseScimTransportSecurity()</c> in the pipeline, the
    ///         security event routes answer it with status 404 instead.
    ///     </para>
    /// </remarks>
    public static void MapScimProvider(
        this IEndpointRouteBuilder endpoints,
        IEnumerable<ScimResourceTypeDefinition>? resourceTypes = null,
        int maxBodyBytes = 10 * 1024 * 1024,
        bool allowAnonymousSchemas = false,
        bool allowAnonymousResourceTypes = false
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var catalog = resourceTypes is null
            ? ScimResourceCatalog.Standard
            : new ScimResourceCatalog(resourceTypes);

        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimProvider));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimProvider));
        var prerequisites = new ScimHostPrerequisites(endpoints, nameof(MapScimProvider))
            .ResourceStore()
            .ProvisioningAccess()
            .DiscoveryAccess()
            .ClientAgreements();

        var asyncResults = prerequisites.AsyncResults();
        var setDelivery = ScimSetEndpoints.ValidateConfiguration(endpoints.ServiceProvider);
        var asyncAccepted = asyncResults
            && ScimFeatureActivation.For(endpoints.ServiceProvider)
                .AsyncAccepts;

        prerequisites.ProviderServices();
        var guarded = ScimAccessAudit.Observe(
            endpoints
                .MapGroup(string.Empty)
                .WithMetadata(catalog, new ScimMappedFeatures(asyncAccepted, !catalog.ResourceTypes.IsEmpty))
                .WithScimRequestTargetLimit());

        var routes = new ScimProviderRoutes(
            catalog,
            maxBodyBytes,
            allowAnonymousSchemas,
            allowAnonymousResourceTypes,
            setDelivery,
            asyncResults);

        // WHY: RFC 7644 section 3.13 lets a client name the version in a segment before the endpoint and asks for the
        // most recent version without one. Only version 2.0 exists, so both forms reach the same routes and data.
        // https://www.rfc-editor.org/rfc/rfc7644#section-3.13
        routes.Map(guarded, catalog.ResourceTypes);
        routes.Map(guarded.MapGroup("/" + ScimUnknownPath.CurrentVersion), WithoutVersionShapedTwin(catalog));
        ScimUnknownEndpoint.Map(guarded);
    }

    // WHY: A registered collection named like the version segment, such as /v2/Staff, takes precedence over the
    // alias of /Staff, so the alias routes leave that collection's path to it.
    private static ScimResourceTypeDefinition[] WithoutVersionShapedTwin(
        ScimResourceCatalog catalog
    )
    {
        var paths = catalog
            .ResourceTypes
            .Select(type => type.Endpoint.Trim('/'))
            .ToHashSet(StringComparer.Ordinal);

        return catalog
            .ResourceTypes
            .Where(type => !paths.Contains(ScimUnknownPath.CurrentVersion + "/" + type.Endpoint.Trim('/')))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private sealed record ScimProviderRoutes(
        ScimResourceCatalog Catalog,
        int MaxBodyBytes,
        bool AllowAnonymousSchemas,
        bool AllowAnonymousResourceTypes,
        bool SetDelivery,
        bool AsyncResults
    )
    {
        internal void Map(
            IEndpointRouteBuilder routes,
            IEnumerable<ScimResourceTypeDefinition> types
        )
        {
            routes.MapScimIdentities(MaxBodyBytes, types);
            routes.MapScimDiscovery(AllowAnonymousSchemas, AllowAnonymousResourceTypes);
            routes.MapScimBulk();
            if (SetDelivery)
            {
                ScimSetEndpoints.MapRoutes(routes);
            }

            if (AsyncResults)
            {
                routes.MapScimAsyncResults();
            }
        }
    }
}
