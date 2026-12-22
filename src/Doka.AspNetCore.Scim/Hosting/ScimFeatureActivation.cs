namespace Doka.AspNetCore.Scim.Hosting;

// WHY: AddScimProvider registers every capability. A capability becomes active once the host registers the
// contracts it cannot run without, and the host switches it off through its options. Deriving the state from the
// registrations keeps the result independent of the order in which the host registers its services.
/// <summary>Derives from the registrations which optional provider capabilities are active.</summary>
internal sealed partial class ScimFeatureActivation
{
    internal const string Async = "asyncResults";
    internal const string Delivery = "setDelivery";
    internal const string DeliveryWorker = "deliveryWorker";
    private const string Publication = "setPublication";
    internal const string Push = "setPush";
    internal const string Recovery = "setRecovery";

    private const string ProviderRemedy = "Call AddScimProvider() on the host's service collection.";
    private readonly IServiceProviderIsService _registrations;

    internal ScimFeatureActivation(
        IServiceProvider services
    )
    {
        _registrations = services.GetRequiredService<IServiceProviderIsService>();
        AsyncOptions = services.GetService<ScimAsyncOptions>();
        EventOptions = services.GetService<ScimSetTransportOptions>();
        DeliveryWorkerOptions = services.GetService<ScimDeliveryWorkerOptions>();
        AsyncOptions?.Validate();
        EventOptions?.Validate();
    }

    private ScimAsyncOptions? AsyncOptions { get; }

    private ScimSetTransportOptions? EventOptions { get; }

    private ScimDeliveryWorkerOptions? DeliveryWorkerOptions { get; }

    /// <summary>The delivery worker of this process dispatches the registered delivery targets.</summary>
    internal bool DispatchesDeliveries => DeliveryWorkerOptions is { Enabled: true };

    /// <summary>
    ///     Asynchronous execution runs: the worker completes accepted operations and serves their results.
    /// </summary>
    internal bool AsyncRuns => AsyncOptions is not null && Has<IScimAsyncAuthority>();

    /// <summary>New requests may be accepted for asynchronous execution.</summary>
    internal bool AsyncAccepts => AsyncRuns && AsyncOptions is { Enabled: true };

    internal bool Publishes => EventsEnabled && Has<IScimPublicationSubscriptions>();

    internal bool Delivers => EventsEnabled && Has<IScimSetFeedAuthority>();

    internal bool Pushes => Delivers && Has<IScimPushFeedDirectory>();

    internal bool Recovers => Delivers && Has<IScimPublicationCorrectionAuthority>();

    /// <summary>
    ///     Stored tokens can exist, so retention keeps removing them even while the host switched SET off.
    /// </summary>
    internal bool RetainsEvents => EventOptions is not null
        && (Has<IScimPublicationSubscriptions>() || Has<IScimSetFeedAuthority>());

    private bool EventsEnabled => EventOptions is { Enabled: true };

    internal static ScimFeatureActivation For(
        IServiceProvider services
    ) => services.GetService<ScimFeatureActivation>() ?? new ScimFeatureActivation(services);

    /// <summary>Describes the state of every optional capability, with the reason and the remedy.</summary>
    internal IReadOnlyList<ScimFeatureDiagnostic> Describe() =>
    [
        DescribeAsync(),
        DescribeDeliveryWorker(),
        DescribeEvents(
            Publication,
            "Security event publication",
            [
                (typeof(IScimPublicationSubscriptions),
                    "selects the feeds and fields each committed change is " + "published to"),
            ]),
        DescribeEvents(
            Delivery,
            "Security event push reception and polling",
            [(typeof(IScimSetFeedAuthority), "authorizes feeds and signs and verifies their tokens")]),
        DescribeEvents(
            Push,
            "Security event push delivery",
            [
                (typeof(IScimSetFeedAuthority), "authorizes feeds and signs and verifies their tokens"),
                (typeof(IScimPushFeedDirectory), "lists the feeds that push to their receivers"),
            ]),
        DescribeEvents(
            Recovery,
            "Historical security event recovery",
            [
                (typeof(IScimSetFeedAuthority), "authorizes feeds and signs and verifies their tokens"),
                (typeof(IScimPublicationCorrectionAuthority),
                    "authorizes the release of blocked historical " + "changes"),
            ]),
    ];

    /// <summary>Logs once that a background worker stays idle, with the reason and the remedy.</summary>
    internal void LogIdle(
        ILogger logger,
        string feature
    )
    {
        var diagnostic = Describe()
            .First(row => row.Feature == feature);

        Idle(logger, feature, diagnostic.Reason, diagnostic.Remedy ?? string.Empty);
    }

    private bool Has<TService>() => _registrations.IsService(typeof(TService));

    private ScimFeatureDiagnostic DescribeAsync()
    {
        if (AsyncOptions is null)
        {
            return Missing(
                Async,
                "Asynchronous requests require the services AddScimProvider registers.",
                ProviderRemedy);
        }

        if (!Has<IScimAsyncAuthority>())
        {
            return Missing(
                Async,
                "Asynchronous requests require an IScimAsyncAuthority.",
                "Register an IScimAsyncAuthority that identifies callers and signs completion events.");
        }

        return AsyncOptions.Enabled
            ? new ScimFeatureDiagnostic(
                Async,
                ScimFeatureState.Active,
                $"Asynchronous requests are accepted; the host default mode is {AsyncOptions.DefaultModeName}.",
                null)
            : new ScimFeatureDiagnostic(
                Async,
                ScimFeatureState.ExplicitlyDisabled,
                "ScimAsyncOptions.Enabled is false; new requests run synchronously.",
                "Set ScimAsyncOptions.Enabled to true to accept asynchronous requests.");
    }

    private ScimFeatureDiagnostic DescribeDeliveryWorker()
    {
        if (DeliveryWorkerOptions is null)
        {
            return Missing(
                DeliveryWorker,
                "Delivery dispatch requires the services AddScimProvider or AddScimDeliveryWorker registers.",
                ProviderRemedy);
        }

        return DeliveryWorkerOptions.Enabled
            ? new ScimFeatureDiagnostic(
                DeliveryWorker,
                ScimFeatureState.Active,
                "The delivery worker dispatches the registered delivery targets in this process.",
                null)
            : new ScimFeatureDiagnostic(
                DeliveryWorker,
                ScimFeatureState.ExplicitlyDisabled,
                "ScimDeliveryWorkerOptions.Enabled is false; another process has to dispatch the delivery targets.",
                "Set ScimDeliveryWorkerOptions.Enabled to true to dispatch them in this process.");
    }

    private ScimFeatureDiagnostic DescribeEvents(
        string feature,
        string name,
        (Type Service, string Purpose)[] contracts
    )
    {
        if (EventOptions is null)
        {
            return Missing(feature, name + " requires the services AddScimProvider registers.", ProviderRemedy);
        }

        if (!EventOptions.Enabled)
        {
            return new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.ExplicitlyDisabled,
                "ScimSetTransportOptions.Enabled is false.",
                "Set ScimSetTransportOptions.Enabled to true to use security events.");
        }

        var missing = contracts
            .Where(contract => !_registrations.IsService(contract.Service))
            .ToArray();

        if (missing.Length == 0)
        {
            return new ScimFeatureDiagnostic(feature, ScimFeatureState.Active, name + " is active.", null);
        }

        return Missing(
            feature,
            name
            + " requires "
            + string.Join(
                " and ",
                missing
                    .Select(contract => contract.Service.Name)
                    .ToArray())
            + ".",
            string.Join(
                " ",
                missing
                    .Select(contract => $"Register an {contract.Service.Name} that {contract.Purpose}.")
                    .ToArray()));
    }

    private static ScimFeatureDiagnostic Missing(
        string feature,
        string reason,
        string remedy
    ) => new(feature, ScimFeatureState.MissingPrerequisite, reason, remedy);

    [LoggerMessage(4020, LogLevel.Information, "The {Feature} worker stays idle. {Reason} {Remedy}")]
    private static partial void Idle(
        ILogger logger,
        string feature,
        string reason,
        string remedy
    );
}
