using Doka.AspNetCore.Scim.Async;
using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Search;
using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimEntryPointPrerequisiteTests
{
    /// <summary>Registrations asynchronous execution needs once the host registered its authority.</summary>
    private static readonly Type[] s_asyncServices =
    [
        typeof(ScimAsyncOptions), typeof(IScimAsyncStore), typeof(TimeProvider), typeof(IDataProtectionProvider),
    ];

    /// <summary>Stands for the channels a host registers with <c>AddScimChannels</c>.</summary>
    private static readonly Type s_channels = typeof(ScimChannelsBuilder);

    private static readonly Type[] s_knownServices =
    [
        typeof(IScimResourceService), typeof(IScimProvisioningAccessResolver), typeof(IScimDiscoveryAccessResolver),
        typeof(IScimAsyncAuthority), typeof(IScimIdempotencyStore), .. s_asyncServices,
    ];

    // WHY: A missing asynchronous service is reported by the asyncResults feature, every other one by the provider.
    private static readonly Dictionary<Type, string> s_featureOfService = new()
    {
        [typeof(IScimResourceService)] = "provider",
        [s_channels] = "provider",
        [typeof(ScimAsyncOptions)] = "asyncResults",
        [typeof(IScimAsyncStore)] = "asyncResults",
        [typeof(TimeProvider)] = "asyncResults",
        [typeof(IDataProtectionProvider)] = "asyncResults",
        [typeof(IScimIdempotencyStore)] = "restChannel",
    };

    // WHY: A service that more than one feature needs is reported by the feature of the entry point that misses it.
    private static readonly Dictionary<(string EntryPoint, Type Service), string> s_featureOfEntryPointService = new()
    {
        [(nameof(ScimRestEndpoints.MapScimRest), typeof(IDataProtectionProvider))] = "restChannel",
    };

    /// <summary>Registrations the handlers of an entry point resolve on every host.</summary>
    private static readonly Dictionary<string, Type[]> s_always = new(StringComparer.Ordinal)
    {
        [nameof(ScimProviderExtensions.MapScimProvider)] = [typeof(IScimResourceService), s_channels],
        [nameof(ScimDiscoveryEndpointExtensions.MapScimDiscovery)] = [s_channels],
        [nameof(ScimDiscoveryEndpointExtensions.MapScimSchemas)] = [s_channels],
        [nameof(ScimIdentityEndpoints.MapScimIdentities)] = [typeof(IScimResourceService), s_channels],
        [nameof(ScimSearchEndpoints.MapScimSearch)] = [s_channels],
        [nameof(ScimBulkEndpoints.MapScimBulk)] = [typeof(IScimResourceService), s_channels],
        [nameof(ScimAsyncEndpoints.MapScimAsyncResults)] = [],
        [nameof(ScimSetEndpoints.MapScimSetDelivery)] = [],
        [nameof(ScimRestEndpoints.MapScimRest)] =
        [
            typeof(IScimResourceService), typeof(IScimIdempotencyStore), typeof(IDataProtectionProvider), s_channels,
        ],
    };

    /// <summary>
    /// Registrations an entry point needs in addition once the host registered an asynchronous authority.
    /// </summary>
    private static readonly Dictionary<string, Type[]> s_whenAsync = new(StringComparer.Ordinal)
    {
        [nameof(ScimProviderExtensions.MapScimProvider)] = s_asyncServices,
        [nameof(ScimDiscoveryEndpointExtensions.MapScimDiscovery)] = [],
        [nameof(ScimDiscoveryEndpointExtensions.MapScimSchemas)] = [],
        [nameof(ScimIdentityEndpoints.MapScimIdentities)] = s_asyncServices,
        [nameof(ScimSearchEndpoints.MapScimSearch)] = [],
        [nameof(ScimBulkEndpoints.MapScimBulk)] = s_asyncServices,
        [nameof(ScimAsyncEndpoints.MapScimAsyncResults)] = [s_channels, .. s_asyncServices],
        [nameof(ScimSetEndpoints.MapScimSetDelivery)] = [],
        [nameof(ScimRestEndpoints.MapScimRest)] = [],
    };

    /// <summary>Entry points that map the complete provider and therefore need <c>AddScimProvider</c>.</summary>
    private static readonly HashSet<string> s_needsProviderServices =
        new(StringComparer.Ordinal) { nameof(ScimProviderExtensions.MapScimProvider) };

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> EntryPoints => new(ScimEntryPoints.All.Keys);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> EntryPointsNeedingProviderServices => new(s_needsProviderServices);

    public static TheoryData<string, Type, string> MissingRegistrations() => Pairs(s_always);

    public static TheoryData<string, Type, string> MissingAsyncRegistrations() => Pairs(s_whenAsync);

    [Theory]
    [MemberData(nameof(MissingRegistrations))]
    public async Task Map_RegistrationMissing_ThrowsMissingPrerequisiteNamingEntryPointAndService(
        string entryPoint,
        Type missing,
        string feature
    )
    {
        // Arrange
        await using var app = Build(
            entryPoint,
            s_always[entryPoint]
                .Where(service => service != missing));

        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(() => ScimEntryPoints
            .All[entryPoint](routes));

        // Assert
        AssertMissing(error, entryPoint, missing, feature);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(MissingAsyncRegistrations))]
    public async Task Map_AsyncAuthorityAndRegistrationMissing_ThrowsMissingPrerequisiteNamingEntryPointAndService(
        string entryPoint,
        Type missing,
        string feature
    )
    {
        // Arrange
        Type[] present = [typeof(IScimAsyncAuthority), .. s_always[entryPoint], .. s_whenAsync[entryPoint]];
        await using var app = Build(entryPoint, present.Where(service => service != missing));
        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(() => ScimEntryPoints
            .All[entryPoint](routes));

        // Assert
        AssertMissing(error, entryPoint, missing, feature);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(EntryPoints))]
    public async Task Map_OnlyItsRegistrationsPresent_AddsEndpoints(
        string entryPoint
    )
    {
        // Arrange
        await using var app = Build(entryPoint, s_always[entryPoint]);
        var routes = app.MapGroup("/scim");

        // Act
        ScimEntryPoints
            .All[entryPoint](routes);

        // Assert
        Assert.NotEmpty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(EntryPoints))]
    public async Task Map_AsyncAuthorityAndOnlyItsRegistrationsPresent_AddsEndpoints(
        string entryPoint
    )
    {
        // Arrange
        await using var app = Build(
            entryPoint,
            [typeof(IScimAsyncAuthority), .. s_always[entryPoint], .. s_whenAsync[entryPoint]]);

        var routes = app.MapGroup("/scim");

        // Act
        ScimEntryPoints
            .All[entryPoint](routes);

        // Assert
        Assert.NotEmpty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(EntryPointsNeedingProviderServices))]
    public async Task Map_ProviderServicesNotRegistered_ThrowsMissingPrerequisiteNamingAddScimProvider(
        string entryPoint
    )
    {
        // Arrange
        await using var app = Build(s_always[entryPoint], providerServices: false);
        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(() => ScimEntryPoints
            .All[entryPoint](routes));

        // Assert
        AssertProviderServicesMissing(error, entryPoint);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Fact]
    public async Task MapScimProvider_StartedHostWithoutProviderServices_ThrowsMissingPrerequisite()
    {
        // Arrange
        var policy = new ScimProviderTestPolicy { ProviderServices = false };

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var host = await ScimProviderTestHost.StartAsync(policy, TestContext.Current.CancellationToken);
        });

        // Assert
        AssertProviderServicesMissing(error, nameof(ScimProviderExtensions.MapScimProvider));
    }

    [Fact]
    public void Requirements_EntryPointsOfTheAssembly_AreAllDescribed()
    {
        // Arrange
        var entryPoints = ScimEntryPoints
            .All
            .Keys
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Act
        var always = s_always.Keys.Order(StringComparer.Ordinal);
        var whenAsync = s_whenAsync.Keys.Order(StringComparer.Ordinal);

        // Assert
        Assert.Equal(entryPoints, always);
        Assert.Equal(entryPoints, whenAsync);
    }

    private static TheoryData<string, Type, string> Pairs(
        Dictionary<string, Type[]> requirements
    )
    {
        var rows = new TheoryData<string, Type, string>();
        foreach (var (entryPoint, services) in requirements)
        {
            foreach (var service in services)
            {
                rows.Add(
                    entryPoint,
                    service,
                    s_featureOfEntryPointService.GetValueOrDefault((entryPoint, service))
                    ?? s_featureOfService[service]);
            }
        }

        return rows;
    }

    private static WebApplication Build(
        string entryPoint,
        IEnumerable<Type> present
    ) => Build(present, s_needsProviderServices.Contains(entryPoint));

    // WHY: The registrations throw when resolved, so a passing test also shows that mapping constructs none of
    // them. Defaults the web host, the authentication registration or AddScimProvider bring along are removed
    // first, so that exactly the listed services are present. Only the entry points that need AddScimProvider
    // get it, so the other ones are shown to map without it.
    private static WebApplication Build(
        IEnumerable<Type> present,
        bool providerServices
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        if (providerServices)
        {
            builder.Services.AddScimProvider();
        }

        foreach (var service in s_knownServices)
        {
            builder.Services.RemoveAll(service);
        }

        foreach (var service in present.Distinct())
        {
            if (service == s_channels)
            {
                builder.Services.AddScimChannels(ScimResourceCatalog.Standard, _ => { });
                continue;
            }

            // WHY: Mapping reads the options to learn whether asynchronous requests are switched off.
            if (service == typeof(ScimAsyncOptions))
            {
                builder.Services.AddSingleton(new ScimAsyncOptions());
                continue;
            }

            builder.Services.AddScoped(
                service,
                _ => throw new InvalidOperationException("Unexpected root service resolution."));
        }

        return builder.Build();
    }

    private static void AssertProviderServicesMissing(
        Exception? error,
        string entryPoint
    )
    {
        var failure = Assert.IsType<InvalidOperationException>(error);
        var diagnostic = Assert.IsType<ScimFeatureDiagnostic>(failure.Data[typeof(ScimFeatureDiagnostic)]);
        Assert.Equal("provider", diagnostic.Feature);
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Equal($"{entryPoint} requires the services AddScimProvider registers.", diagnostic.Reason);
        Assert.Contains("AddScimProvider()", diagnostic.Remedy, StringComparison.Ordinal);
    }

    private static void AssertMissing(
        Exception? error,
        string entryPoint,
        Type missing,
        string feature
    )
    {
        var failure = Assert.IsType<InvalidOperationException>(error);
        var diagnostic = Assert.IsType<ScimFeatureDiagnostic>(failure.Data[typeof(ScimFeatureDiagnostic)]);
        Assert.Equal(feature, diagnostic.Feature);

        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Equal(
            missing == s_channels
                ? $"{entryPoint} requires the configured SCIM channels."
                : $"{entryPoint} requires {missing.Name}.",
            diagnostic.Reason);

        Assert.False(string.IsNullOrWhiteSpace(diagnostic.Remedy));
        Assert.StartsWith(diagnostic.Reason, failure.Message, StringComparison.Ordinal);
    }
}
