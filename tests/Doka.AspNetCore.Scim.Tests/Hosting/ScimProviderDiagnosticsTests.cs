using Doka.AspNetCore.Scim.Delivery;
using Doka.AspNetCore.Scim.Events;
using Doka.AspNetCore.Scim.Hosting;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimProviderDiagnosticsTests
{
    private static readonly string[] s_eventFeatures = ["setPublication", "setDelivery", "setPush", "setRecovery"];

    private static readonly Type[] s_contracts =
    [
        typeof(IScimAsyncAuthority), typeof(IScimPublicationSubscriptions), typeof(IScimSetFeedAuthority),
        typeof(IScimPushFeedDirectory), typeof(IScimPublicationCorrectionAuthority),
    ];

    public static TheoryData<string, string[]> MissingContracts => new()
    {
        { "asyncResults", [nameof(IScimAsyncAuthority)] },
        { "setPublication", [nameof(IScimPublicationSubscriptions)] },
        { "setDelivery", [nameof(IScimSetFeedAuthority)] },
        { "setPush", [nameof(IScimSetFeedAuthority), nameof(IScimPushFeedDirectory)] },
        { "setRecovery", [nameof(IScimSetFeedAuthority), nameof(IScimPublicationCorrectionAuthority)] },
    };

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> EventFeatures => new(s_eventFeatures);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> AllFeatures => new(["asyncResults", "deliveryWorker", .. s_eventFeatures]);

    [Theory]
    [MemberData(nameof(MissingContracts))]
    public void Inspect_OnlyAddScimProvider_ReportsTheMissingContractsWithTheirRemedy(
        string feature,
        string[] contracts
    )
    {
        // Arrange
        using var services = Build(_ => { });

        // Act
        var diagnostic = Feature(ScimProviderDiagnostics.Inspect(services), feature);

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        foreach (var contract in contracts)
        {
            Assert.Contains(contract, diagnostic.Reason, StringComparison.Ordinal);
            Assert.Contains("Register an " + contract, diagnostic.Remedy, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(AllFeatures))]
    public void Inspect_EveryContractRegistered_ReportsTheCapabilityActiveWithoutResolvingAContract(
        string feature
    )
    {
        // Arrange
        using var services = Build(RegisterUnresolvableContracts);

        // Act
        var diagnostic = Feature(ScimProviderDiagnostics.Inspect(services), feature);

        // Assert
        Assert.Equal(ScimFeatureState.Active, diagnostic.State);
        Assert.Null(diagnostic.Remedy);
    }

    [Fact]
    public void Inspect_PushDirectoryWithoutFeedAuthority_NamesOnlyTheFeedAuthority()
    {
        // Arrange
        using var services = Build(collection => collection.AddScoped(typeof(IScimPushFeedDirectory), Unresolvable));

        // Act
        var diagnostic = Feature(ScimProviderDiagnostics.Inspect(services), "setPush");

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Equal("Security event push delivery requires " + nameof(IScimSetFeedAuthority) + ".", diagnostic.Reason);
    }

    [Theory]
    [MemberData(nameof(EventFeatures))]
    public void Inspect_SecurityEventsSwitchedOffBeforeAddScimProvider_ReportsTheCapabilityExplicitlyDisabled(
        string feature
    )
    {
        // Arrange
        var collection = new ServiceCollection();
        collection.AddSingleton(new ScimSetTransportOptions { Enabled = false });
        using var services = Build(collection, RegisterUnresolvableContracts);

        // Act
        var diagnostic = Feature(ScimProviderDiagnostics.Inspect(services), feature);

        // Assert
        Assert.Equal(ScimFeatureState.ExplicitlyDisabled, diagnostic.State);
    }

    [Theory]
    [MemberData(nameof(EventFeatures))]
    public void Inspect_SecurityEventsSwitchedOffAfterAddScimProvider_ReportsTheCapabilityExplicitlyDisabled(
        string feature
    )
    {
        // Arrange
        using var services = Build(collection =>
        {
            RegisterUnresolvableContracts(collection);
            collection.AddSingleton(new ScimSetTransportOptions { Enabled = false });
        });

        // Act
        var diagnostic = Feature(ScimProviderDiagnostics.Inspect(services), feature);

        // Assert
        Assert.Equal(ScimFeatureState.ExplicitlyDisabled, diagnostic.State);
    }

    [Theory]
    [InlineData(-1, 0, 1)]
    [InlineData(5, -1, 1)]
    [InlineData(5, 0, 0)]
    public void Inspect_AsyncOptionsWithAnImpossibleWaitOrLifetime_ThrowsArgumentOutOfRange(
        int longThreshold,
        int waitWithoutPreference,
        int historyLifetime
    )
    {
        // Arrange
        using var services = Build(collection =>
        {
            RegisterUnresolvableContracts(collection);
            collection.AddSingleton(
                new ScimAsyncOptions
                {
                    LongThreshold = TimeSpan.FromSeconds(longThreshold),
                    WaitWithoutPreference = TimeSpan.FromSeconds(waitWithoutPreference),
                    HistoryLifetime = TimeSpan.FromSeconds(historyLifetime),
                });
        });

        // Act
        var error = InspectionError(services);

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public void Inspect_AsyncSwitchedOff_ReportsAsyncExplicitlyDisabled()
    {
        // Arrange
        using var services = Build(collection =>
        {
            RegisterUnresolvableContracts(collection);
            collection.AddSingleton(new ScimAsyncOptions { Enabled = false });
        });

        // Act
        var diagnostic = Feature(ScimProviderDiagnostics.Inspect(services), "asyncResults");

        // Assert
        Assert.Equal(ScimFeatureState.ExplicitlyDisabled, diagnostic.State);
    }

    [Fact]
    public void Inspect_DeliveryWorkerSwitchedOff_ReportsTheDeliveryWorkerExplicitlyDisabled()
    {
        // Arrange
        using var services = Build(collection
            => collection.AddSingleton(new ScimDeliveryWorkerOptions { Enabled = false }));

        // Act
        var diagnostic = Feature(ScimProviderDiagnostics.Inspect(services), "deliveryWorker");

        // Assert
        Assert.Equal(ScimFeatureState.ExplicitlyDisabled, diagnostic.State);
        Assert.Contains("ScimDeliveryWorkerOptions.Enabled", diagnostic.Remedy, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AllFeatures))]
    public void Inspect_AddScimProviderNotCalled_ReportsTheMissingProviderServices(
        string feature
    )
    {
        // Arrange
        var collection = new ServiceCollection();
        RegisterUnresolvableContracts(collection);
        using var services = collection.BuildServiceProvider();

        // Act
        var diagnostic = Feature(ScimProviderDiagnostics.Inspect(services), feature);

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Contains("AddScimProvider()", diagnostic.Remedy, StringComparison.Ordinal);
    }

    [Fact]
    public void Inspect_TransportOptionsWithoutItems_Throws()
    {
        // Arrange
        using var services = Build(collection
            => collection.AddSingleton(new ScimSetTransportOptions { MaximumItems = 0 }));

        // Act
        // WHY: Record.Exception runs the callback before it returns, while the captured value is not disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => ScimProviderDiagnostics.Inspect(services));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(nameof(ScimSetTransportOptions.MaximumItems), failure.ParamName);
    }

    [Fact]
    public void Inspect_AsyncOptionsWithoutResultLifetime_Throws()
    {
        // Arrange
        using var services = Build(collection
            => collection.AddSingleton(new ScimAsyncOptions { ResultLifetime = TimeSpan.Zero }));

        // Act
        // WHY: Record.Exception runs the callback before it returns, while the captured value is not disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => ScimProviderDiagnostics.Inspect(services));

        // Assert
        var failure = Assert.IsType<ArgumentOutOfRangeException>(error);
        Assert.Equal(nameof(ScimAsyncOptions.ResultLifetime), failure.ParamName);
    }

    [Fact]
    public async Task Preparer_SubscriptionsRegistered_IsActive()
    {
        // Arrange
        await using var services = Build(collection
            => collection.AddSingleton<IScimPublicationSubscriptions>(new NoSubscriptions()));

        await using var scope = services.CreateAsyncScope();

        // Act
        var preparer = Assert.Single(scope.ServiceProvider.GetServices<IScimPublicationPreparer>());

        // Assert
        Assert.True(preparer.IsActive);
    }

    [Fact]
    public async Task Preparer_NoSubscriptionsRegistered_IsInactive()
    {
        // Arrange
        await using var services = Build(_ => { });
        await using var scope = services.CreateAsyncScope();

        // Act
        var preparer = Assert.Single(scope.ServiceProvider.GetServices<IScimPublicationPreparer>());

        // Assert
        Assert.False(preparer.IsActive);
    }

    [Fact]
    public async Task Preparer_SecurityEventsSwitchedOff_IsInactive()
    {
        // Arrange
        await using var services = Build(collection =>
        {
            collection.AddSingleton<IScimPublicationSubscriptions>(new NoSubscriptions());
            collection.AddSingleton(new ScimSetTransportOptions { Enabled = false });
        });

        await using var scope = services.CreateAsyncScope();

        // Act
        var preparer = Assert.Single(scope.ServiceProvider.GetServices<IScimPublicationPreparer>());

        // Assert
        Assert.False(preparer.IsActive);
    }

    private static Exception? InspectionError(
        ServiceProvider services
    ) => Record.Exception(() => ScimProviderDiagnostics.Inspect(services));

    private static ServiceProvider Build(
        Action<IServiceCollection> configure
    ) => Build(new ServiceCollection(), configure);

    private static ServiceProvider Build(
        ServiceCollection collection,
        Action<IServiceCollection> configure
    )
    {
        collection.AddLogging();
        collection.AddScimProvider();
        configure(collection);

        return collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    // WHY: The registrations throw when resolved, so a passing test also shows that the inspection constructs
    // none of the host contracts.
    private static void RegisterUnresolvableContracts(
        IServiceCollection collection
    )
    {
        foreach (var contract in s_contracts)
        {
            collection.AddScoped(contract, Unresolvable);
        }
    }

    private static object Unresolvable(
        IServiceProvider services
    ) => throw new InvalidOperationException("Unexpected host contract resolution.");

    private static ScimFeatureDiagnostic Feature(
        IReadOnlyList<ScimFeatureDiagnostic> diagnostics,
        string feature
    ) => Assert.Single(diagnostics, diagnostic => diagnostic.Feature == feature);

    private sealed class NoSubscriptions : IScimPublicationSubscriptions
    {
        public Task<IReadOnlyList<ScimPublicationTarget>> ResolveSubscriptionsAsync(
            ScimPublicationChange change,
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<ScimPublicationTarget>>([]);
    }
}
