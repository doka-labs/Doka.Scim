using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Search;
using Doka.AspNetCore.Scim.Tests.Rest;
using Microsoft.AspNetCore.Routing;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>
///     Every public method of the assembly that maps provider endpoints, by name. <c>ScimHostAuthenticationTests</c>
/// compares the table with the assembly, so a test family built on it covers each entry point.
/// </summary>
internal static class ScimEntryPoints
{
    internal static readonly IReadOnlyDictionary<string, Action<IEndpointRouteBuilder>> All =
        new Dictionary<string, Action<IEndpointRouteBuilder>>(StringComparer.Ordinal)
        {
            [nameof(ScimProviderExtensions.MapScimProvider)] = routes => routes.MapScimProvider(),
            [nameof(ScimDiscoveryEndpointExtensions.MapScimDiscovery)] = routes => routes.MapScimDiscovery(),
            [nameof(ScimDiscoveryEndpointExtensions.MapScimSchemas)] = routes => routes.MapScimSchemas(),
            [nameof(ScimIdentityEndpoints.MapScimIdentities)] = routes => routes.MapScimIdentities(),
            [nameof(ScimSearchEndpoints.MapScimSearch)] = routes => routes.MapScimSearch(),
            [nameof(ScimBulkEndpoints.MapScimBulk)] = routes => routes.MapScimBulk(),
            [nameof(ScimAsyncEndpoints.MapScimAsyncResults)] = routes => routes.MapScimAsyncResults(),
            [nameof(ScimSetEndpoints.MapScimSetDelivery)] = routes => routes.MapScimSetDelivery(),
            [nameof(ScimRestEndpoints.MapScimRest)] = routes => routes.MapScimRest(ScimRestTestHost.Channel()),
        };

    /// <summary>
    ///     Builds a host on which every entry point maps: authentication, <c>AddScimProvider</c>, the channels, the
    ///     store and both resolvers. The store and the resolvers throw when resolved, because mapping must not
    ///     construct them.
    /// </summary>
    internal static WebApplication BuildHost(
        Action<WebApplicationBuilder>? configure = null
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();
        builder.Services.AddScimTestTransport();
        builder.Services.AddScimProvider();
        foreach (var service in new[]
            {
                typeof(IScimResourceService),
                typeof(IScimProvisioningAccessResolver),
                typeof(IScimDiscoveryAccessResolver),
                typeof(IScimIdempotencyStore),
            })
        {
            builder.Services.AddScoped(
                service,
                _ => throw new InvalidOperationException("Unexpected root service resolution."));
        }

        builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
        configure?.Invoke(builder);

        return builder.Build();
    }
}
