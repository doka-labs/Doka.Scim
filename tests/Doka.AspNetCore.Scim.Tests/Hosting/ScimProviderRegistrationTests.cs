using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Hosting;
using Doka.Scim.Protocol.Async;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimProviderRegistrationTests
{
    /// <summary>Stands for the channels a host registers with <c>AddScimChannels</c>.</summary>
    private static readonly Type s_channels = typeof(ScimChannelsBuilder);

    private static readonly Type[] s_coreServices = [typeof(IScimResourceService), s_channels];

    /// <summary>Registrations security event delivery needs once the host registered its feed authority.</summary>
    private static readonly Type[] s_setServices =
    [
        typeof(ScimSetFeedService), typeof(ScimSetTransportOptions),
        typeof(IScimSetStore), typeof(IScimSetProcessingStore),
        typeof(IScimSetTerminationStore),
        typeof(IDataProtectionProvider), typeof(TimeProvider),
    ];

    /// <summary>Registrations asynchronous execution needs once the host registered its authority.</summary>
    private static readonly Type[] s_asyncServices =
    [
        typeof(ScimAsyncOptions),
        typeof(IScimAsyncStore),
        typeof(TimeProvider),
        typeof(IDataProtectionProvider),
    ];

    public static TheoryData<bool, Type> MissingSetDependencies()
    {
        var rows = new TheoryData<bool, Type>();
        foreach (var wholeProvider in new[] { false, true })
        {
            foreach (var service in s_setServices)
            {
                rows.Add(wholeProvider, service);
            }
        }

        return rows;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MapSetDelivery_AllDependenciesRegistered_AddsThePushAndPollRoutes(
        bool wholeProvider
    )
    {
        // Arrange
        await using var app = BuildWithUnresolvableServices(
            [typeof(IScimSetFeedAuthority), .. s_setServices, .. s_coreServices],
            null,
            true);

        var routes = app.MapGroup("/scim");

        // Act
        MapSetDelivery(routes, wholeProvider);
        var endpoints = ((IEndpointRouteBuilder)app)
            .DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        // Assert
        Assert.Contains(
            endpoints,
            endpoint => endpoint.RoutePattern.RawText?.EndsWith("/Events/{feedId}/Push", StringComparison.Ordinal)
                == true);

        Assert.Contains(
            endpoints,
            endpoint => endpoint.RoutePattern.RawText?.EndsWith("/Events/{feedId}/Poll", StringComparison.Ordinal)
                == true);
    }

    [Theory]
    [MemberData(nameof(MissingSetDependencies))]
    public async Task MapSetDelivery_DependencyMissing_ThrowsPrerequisiteDiagnosticWithoutAddingRoutes(
        bool wholeProvider,
        Type missing
    )
    {
        // Arrange
        await using var app = BuildWithUnresolvableServices(
            [typeof(IScimSetFeedAuthority), .. s_setServices, .. s_coreServices],
            missing,
            true);

        var routes = app.MapGroup("/scim");

        // Act
        var failureFailure = Record.Exception(() => MapSetDelivery(routes, wholeProvider));

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(failureFailure);
        AssertPrerequisite(failure, "setDelivery", missing);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [InlineData("Push")]
    [InlineData("Poll")]
    public async Task PostSetEndpoint_NoFeedConfigured_Returns404NoStore(
        string suffix
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder.Services.AddScimTestTransport();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        await using var app = builder.Build();
        app.MapScimSetDelivery();
        await using var running = await app.StartUntilDisposedAsync(cancellationToken);

        // WHY: The client serves exactly the one host this test started and is disposed together with it.
        // ReSharper disable once ShortLivedHttpClient
        using var client = new HttpClient();
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.BaseAddress = new Uri(app.Urls.Single());

        // Act
        using var response = await client.PostAsync(
            new Uri("/Events/test/" + suffix, UriKind.Relative),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task MapScimProvider_AsyncResultDependenciesRegistered_MapsWithoutResolvingThem()
    {
        // Arrange
        await using var app = BuildWithUnresolvableServices(
            [typeof(IScimAsyncAuthority), .. s_coreServices, .. s_asyncServices],
            null,
            true);

        var routes = app.MapGroup("/scim");

        // Act
        var failure = Record.Exception(() => routes.MapScimProvider());

        // Assert
        Assert.Null(failure);
    }

    [Theory]
    [InlineData(typeof(ScimAsyncOptions))]
    [InlineData(typeof(IScimAsyncStore))]
    [InlineData(typeof(TimeProvider))]
    [InlineData(typeof(IDataProtectionProvider))]
    public async Task MapScimProvider_AsyncResultDependencyMissing_ThrowsPrerequisiteDiagnosticWithoutAddingRoutes(
        Type missing
    )
    {
        // Arrange
        await using var app = BuildWithUnresolvableServices(
            [typeof(IScimAsyncAuthority), .. s_coreServices, .. s_asyncServices],
            missing,
            true);

        var routes = app.MapGroup("/scim");

        // Act
        var errorFailure = Record.Exception(() => routes.MapScimProvider());

        // Assert
        var error = Assert.IsType<InvalidOperationException>(errorFailure);
        AssertPrerequisite(error, "asyncResults", missing);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Fact]
    public async Task MapScimProvider_FeedAuthorityRegisteredAndSecurityEventsSwitchedOff_MapsNoEventRoutes()
    {
        // Arrange
        await using var app = BuildWithUnresolvableServices(
            [typeof(IScimSetFeedAuthority), .. s_setServices, .. s_coreServices],
            null,
            true,
            new ScimSetTransportOptions { Enabled = false });

        var routes = app.MapGroup("/scim");

        // Act
        routes.MapScimProvider();
        var endpoints = ((IEndpointRouteBuilder)app)
            .DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>();

        // Assert
        Assert.DoesNotContain(
            endpoints,
            endpoint => endpoint.RoutePattern.RawText?.Contains("/Events/", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task MapScimProvider_NoFeedAuthority_MapsNoEventRoutes()
    {
        // Arrange
        await using var app = BuildWithUnresolvableServices(CoreAndSetStoreServices(), null, false);
        var routes = app.MapGroup("/scim");

        // Act
        routes.MapScimProvider();
        var endpoints = ((IEndpointRouteBuilder)app)
            .DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>();

        // Assert
        Assert.DoesNotContain(
            endpoints,
            endpoint => endpoint.RoutePattern.RawText?.Contains("/Events/", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData(typeof(IScimResourceService))]
    [InlineData(typeof(ScimChannelsBuilder))]
    public async Task MapScimProvider_CoreDependencyMissing_ThrowsPrerequisiteDiagnosticWithoutAddingRoutes(
        Type missing
    )
    {
        // Arrange
        await using var app = BuildWithUnresolvableServices(CoreAndSetStoreServices(), missing, false);
        var routes = app.MapGroup("/scim");

        // Act
        var failureFailure = Record.Exception(() => routes.MapScimProvider());

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(failureFailure);
        AssertPrerequisite(failure, "provider", missing);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    private static Type[] CoreAndSetStoreServices() =>
    [
        .. s_coreServices,
        typeof(IScimSetStore),
        typeof(IScimSetProcessingStore),
        typeof(IScimSetTerminationStore),
    ];

    private static WebApplication BuildWithUnresolvableServices(
        Type[] dependencies,
        Type? missing,
        bool replaceDefaults,
        ScimSetTransportOptions? events = null
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        builder.Services.AddScimTestTransport();
        builder.Services.AddScimProvider();
        foreach (var dependency in dependencies)
        {
            if (replaceDefaults)
            {
                builder.Services.RemoveAll(dependency);
            }

            if (dependency == missing)
            {
                continue;
            }

            if (dependency == s_channels)
            {
                builder.Services.AddScimChannels(ScimResourceCatalog.Standard, _ => { });
            }

            // WHY: Mapping reads the options to learn whether the capability is switched off.
            else if (dependency == typeof(ScimAsyncOptions))
            {
                builder.Services.AddSingleton(new ScimAsyncOptions());
            }
            else if (dependency == typeof(ScimSetTransportOptions))
            {
                builder.Services.AddSingleton(events ?? new ScimSetTransportOptions());
            }
            else
            {
                builder.Services.AddScoped(
                    dependency,
                    _ => throw new InvalidOperationException("Unexpected root service resolution."));
            }
        }

        return builder.Build();
    }

    private static void MapSetDelivery(
        IEndpointRouteBuilder routes,
        bool wholeProvider
    )
    {
        if (wholeProvider)
        {
            routes.MapScimProvider();
        }
        else
        {
            routes.MapScimSetDelivery();
        }
    }

    private static void AssertPrerequisite(
        InvalidOperationException failure,
        string feature,
        Type service
    )
    {
        var diagnostic = Assert.IsType<ScimFeatureDiagnostic>(failure.Data[typeof(ScimFeatureDiagnostic)]);
        Assert.Equal(feature, diagnostic.Feature);
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        var named = service == s_channels
            ? "configured SCIM channels"
            : service.Name;

        Assert.Contains(named, diagnostic.Reason, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(diagnostic.Remedy));
        Assert.Contains(named, failure.Message, StringComparison.Ordinal);
    }
}
