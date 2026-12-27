using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimServiceDiagnosticsTests
{
    private static readonly Uri s_serviceBase = new("https://scim.example/scim/v2");

    private static readonly ScimResourceCatalog s_catalog = new(
        [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);

    public static TheoryData<string> Functions => new("patch", "bulk", "filter", "sort", "changePassword", "me");

    [Theory]
    [MemberData(nameof(Functions))]
    public void Inspect_FunctionSwitchedOffInTheChannelCapabilities_ReportsItExplicitlyDisabled(
        string feature
    )
    {
        // Arrange
        var capabilities = new ScimServiceCapabilities(
            Schemes(),
            patch: false,
            filter: false,
            sort: false,
            changePassword: false,
            bulkMaxOperations: 0,
            bulkMaxPayloadSize: 0) { Me = false };

        using var services = Build(
            channels => channels.Capabilities = capabilities,
            collection => collection.AddScoped(Unresolvable<IScimMeResolver>));

        // Act
        var diagnostic = Feature(services, feature);

        // Assert
        Assert.Equal(ScimFeatureState.ExplicitlyDisabled, diagnostic.State);
        Assert.NotNull(diagnostic.Remedy);
    }

    [Theory]
    [MemberData(nameof(Functions))]
    public void Inspect_FunctionWithoutASwitch_ReportsItActive(
        string feature
    )
    {
        // Arrange
        using var services = Build(
            channels => channels.Capabilities = new ScimServiceCapabilities(Schemes()),
            collection => collection.AddScoped(Unresolvable<IScimMeResolver>));

        // Act
        var diagnostic = Feature(services, feature);

        // Assert
        Assert.Equal(ScimFeatureState.Active, diagnostic.State);
    }

    [Fact]
    public void Inspect_NoMeResolver_ReportsTheMissingResolver()
    {
        // Arrange
        using var services = Build(_ => { });

        // Act
        var diagnostic = Feature(services, "me");

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Contains(nameof(IScimMeResolver), diagnostic.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Inspect_ChannelsWithoutCapabilities_ReportsThatServiceProviderConfigIsNotFound()
    {
        // Arrange
        using var services = Build(_ => { });

        // Act
        var diagnostic = Feature(services, "discovery.serviceProviderConfig");

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Contains("HTTP 404", diagnostic.Reason, StringComparison.Ordinal);
        Assert.Contains("missing: ScimChannelsBuilder.Capabilities.", diagnostic.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Inspect_NoDiscoveryResolver_ReportsThatAnonymousCallersReadNoConfiguration()
    {
        // Arrange
        using var services = Build(channels => channels.Capabilities = new ScimServiceCapabilities(Schemes()));

        // Act
        var states = (Feature(services, "discovery.serviceProviderConfig")
            .State, Feature(services, "discovery.serviceProviderConfig.anonymous")
            .State);

        // Assert
        Assert.Equal((ScimFeatureState.Active, ScimFeatureState.MissingPrerequisite), states);
    }

    [Theory]
    [InlineData("discovery.serviceProviderConfig")]
    [InlineData("discovery.serviceProviderConfig.anonymous")]
    public void Inspect_DiscoveryResolverRegistered_NamesItWithoutResolvingIt(
        string feature
    )
    {
        // Arrange
        using var services = Build(
            _ => { },
            collection => collection.AddScoped(Unresolvable<IScimDiscoveryAccessResolver>));

        // Act
        var diagnostic = Feature(services, feature);

        // Assert
        Assert.Equal(ScimFeatureState.Active, diagnostic.State);
        Assert.Contains(nameof(IScimDiscoveryAccessResolver), diagnostic.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, ScimFeatureState.Active, "requires authentication")]
    [InlineData(true, ScimFeatureState.MissingPrerequisite, "allowAnonymousSchemas opens /Schemas")]
    public async Task Inspect_MappedSchemas_ReportsTheirAccess(
        bool anonymous,
        ScimFeatureState state,
        string reason
    )
    {
        // Arrange
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestChallenge();
        Configure(builder.Services, _ => { });
        await using var app = builder.Build();
        app.MapScimSchemas(anonymous);

        // Act
        var diagnostic = Feature(app.Services, "discovery.schemas");

        // Assert
        Assert.Equal(state, diagnostic.State);
        Assert.Contains(reason, diagnostic.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Inspect_NoChannels_ReportsTheMissingChannels()
    {
        // Arrange
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddScimProvider();
        using var services = collection.BuildServiceProvider();

        // Act
        var diagnostic = Feature(services, "channels");

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Equal("The host does not register any channels, so every operation is refused.", diagnostic.Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inspect_RegistrationWithoutAnyChannel_ReportsTheEmptyRegistrationOnce(
        bool withResolver
    )
    {
        // Arrange
        using var services = Build(
            _ => { },
            collection =>
            {
                if (withResolver)
                {
                    collection.AddScoped(Unresolvable<IScimChannelResolver>);
                }
            });

        // Act
        var diagnostic = Feature(services, "channels");

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Equal(
            "AddScimChannels was called without adding a channel, so no caller maps to one.",
            diagnostic.Reason);

        Assert.Equal(
            "Add at least one channel in AddScimChannels. An IScimChannelResolver only selects a configured channel.",
            diagnostic.Remedy);
    }

    [Fact]
    public void Inspect_ChannelAddedByALaterRegistration_ReportsOnlyTheChannel()
    {
        // Arrange
        using var services = Build(
            _ => { },
            collection => collection.AddScimChannels(
                s_catalog,
                channels => channels.Add(Channel("client", ScimCompatibilityProfile.Default))));

        // Act
        var features = ScimProviderDiagnostics
            .Inspect(services)
            .Select(row => row.Feature)
            .Where(feature => feature.StartsWith("channel", StringComparison.Ordinal))
            .ToArray();

        // Assert
        Assert.Equal(["channel.client"], features);
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default)]
    [InlineData(ScimCompatibilityProfile.Okta)]
    public void Inspect_Channel_ReportsItsEffectiveProfile(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        using var services = Build(channels => channels.Add(Channel("client", profile)));

        // Act
        var diagnostic = Feature(services, "channel.client");

        // Assert
        Assert.Equal(ScimFeatureState.Active, diagnostic.State);
        Assert.Equal(
            $"The channel serves Scim input of tenant 'default' with the profile {profile}.",
            diagnostic.Reason);
    }

    [Fact]
    public void Inspect_EntraChannelWithoutAVerifier_ReportsTheMissingVerifier()
    {
        // Arrange
        using var services = Build(channels => channels.Add(Channel("client", ScimCompatibilityProfile.Entra)));

        // Act
        var diagnostic = Feature(services, "channel.client");

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Contains(nameof(IScimEntraProfileVerifier), diagnostic.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Inspect_CreatingChannelThatOnlyChangesGroupMembers_NamesTheTypeItCannotCreate()
    {
        // Arrange
        using var services = Build(channels => channels.Add(
            new ScimChannel(
                "client",
                ScimChannelKind.Scim,
                ScimChannelOperations.Create | ScimChannelOperations.Patch,
                [],
                [
                    new ScimChannelResourceGrant("User", write: ["userName"]),
                    new ScimChannelResourceGrant("Group", write: ["members"]),
                ])));

        // Act
        var diagnostic = Feature(services, "channel.client");

        // Assert
        Assert.Equal(ScimFeatureState.Active, diagnostic.State);
        Assert.Contains(
            "It cannot create Group, because no write grant covers displayName.",
            diagnostic.Reason,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task InspectAsync_EntraConnectionWithoutActivation_ReportsTheOutstandingApproval()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var services = Build(
            channels => channels.Add(Channel("client", ScimCompatibilityProfile.Entra)),
            collection => collection.AddSingleton<IScimEntraProfileVerifier>(new InactiveConnection()));

        var caller = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim("sub", "client", null, "https://issuer.example")], "test"));

        // Act
        var rows = await ScimSearchHosting.InspectAsync(services, caller, s_catalog, cancellationToken);

        // Assert
        var diagnostic = Assert.Single(rows, row => row.Feature == "search.collection.User");
        Assert.Equal(ScimFeatureState.ApprovalRequired, diagnostic.State);
        Assert.NotNull(diagnostic.Remedy);
    }

    private static ScimFeatureDiagnostic Feature(
        IServiceProvider services,
        string feature
    ) => Assert.Single(ScimProviderDiagnostics.Inspect(services), row => row.Feature == feature);

    private static ServiceProvider Build(
        Action<ScimChannelsBuilder> channels,
        Action<IServiceCollection>? configure = null
    )
    {
        var collection = new ServiceCollection();
        collection.AddLogging();
        Configure(collection, channels);
        configure?.Invoke(collection);

        return collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static void Configure(
        IServiceCollection collection,
        Action<ScimChannelsBuilder> channels
    )
    {
        collection.AddScimProvider();
        collection.AddScimChannels(
            s_catalog,
            builder =>
            {
                builder.ServiceBase = s_serviceBase;
                channels(builder);
            });
    }

    private static ScimChannel Channel(
        string id,
        ScimCompatibilityProfile profile
    ) => new(
        id,
        ScimChannelKind.Scim,
        ScimChannelOperations.Read,
        [ScimChannelCallerMatch.ByIssuer("https://issuer.example", "sub", id)],
        [new ScimChannelResourceGrant("User", ["userName"])]) { CompatibilityProfile = profile };

    private static ScimAuthenticationScheme[] Schemes() =>
    [
        new("oauthbearertoken", "OAuth Bearer Token", "Bearer tokens of the test issuer."),
    ];

    // WHY: The registration throws when resolved, so a passing test also shows that the inspection constructs no
    // host contract.
    private static T Unresolvable<T>(
        IServiceProvider services
    ) => throw new InvalidOperationException("Unexpected host contract resolution.");

    private sealed class InactiveConnection : IScimEntraProfileVerifier
    {
        public Task EnsureActiveAsync(
            ScimProvisioningScope scope,
            string connectionId,
            CancellationToken cancellationToken
        ) => throw new ScimProtocolException((int)HttpStatusCode.ServiceUnavailable, null, "Inactive.");
    }
}
