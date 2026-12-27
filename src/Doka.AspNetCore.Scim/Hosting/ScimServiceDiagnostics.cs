namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>
///     Describes the functions, discovery endpoints and channels of the service without resolving a host contract.
/// </summary>
internal sealed class ScimServiceDiagnostics
{
    private const string PerCaller = " The registered IScimDiscoveryAccessResolver can switch it off for a caller.";

    private readonly ScimChannelRegistry? _channels;
    private readonly ScimMountedDiscovery? _mounted;
    private readonly IServiceProviderIsService _registrations;

    internal ScimServiceDiagnostics(
        IServiceProvider services
    )
    {
        _channels = ScimChannelRegistry.Of(services);
        _mounted = services.GetService<ScimMountedDiscovery>();
        _registrations = services.GetRequiredService<IServiceProviderIsService>();
    }

    private bool HasDiscoveryResolver => _registrations.IsService(typeof(IScimDiscoveryAccessResolver));

    internal IEnumerable<ScimFeatureDiagnostic> Describe() =>
    [
        Function("patch", "PATCH", "patch: false", static capabilities => capabilities.Patch),
        Function(
            "bulk",
            "Bulk",
            "bulkMaxOperations: 0, bulkMaxPayloadSize: 0",
            static capabilities => capabilities.Bulk),
        Function("filter", "Filtering", "filter: false", static capabilities => capabilities.Filter),
        Function("sort", "Sorting", "sort: false", static capabilities => capabilities.Sort),
        Function(
            "changePassword",
            "User password assignment",
            "changePassword: false",
            static capabilities => capabilities.ChangePassword),
        new("etag", ScimFeatureState.Active, "Served resource routes always issue and evaluate entity tags.", null),
        Me(),
        ServiceProviderConfig(),
        AnonymousServiceProviderConfig(),
        Collection("discovery.schemas", ScimDiscoveryEndpoint.Schemas, "allowAnonymousSchemas"),
        Collection("discovery.resourceTypes", ScimDiscoveryEndpoint.ResourceTypes, "allowAnonymousResourceTypes"),
        .. DescribeChannels(),
    ];

    private ScimFeatureDiagnostic Function(
        string feature,
        string name,
        string argument,
        Func<ScimServiceCapabilities, bool> supports
    )
    {
        if (!HasDiscoveryResolver
            && _channels?.Capabilities is { } capabilities
            && !supports(capabilities))
        {
            return new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.ExplicitlyDisabled,
                $"{name} is switched off by ScimChannelsBuilder.Capabilities ({argument}).",
                "Remove the argument from the ScimServiceCapabilities to use the function.");
        }

        return new ScimFeatureDiagnostic(
            feature,
            ScimFeatureState.Active,
            HasDiscoveryResolver
                ? $"{name} is on.{PerCaller}"
                : $"{name} is on.",
            null);
    }

    private ScimFeatureDiagnostic Me() => _registrations.IsService(typeof(IScimMeResolver))
        ? Function("me", "The /Me alias", "Me = false", static capabilities => capabilities.Me)
        : new ScimFeatureDiagnostic(
            "me",
            ScimFeatureState.MissingPrerequisite,
            "The /Me alias requires an IScimMeResolver.",
            "Register an IScimMeResolver that maps a caller to its resource.");

    private ScimFeatureDiagnostic ServiceProviderConfig()
    {
        const string feature = "discovery.serviceProviderConfig";
        if (HasDiscoveryResolver)
        {
            return new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.Active,
                "The registered IScimDiscoveryAccessResolver supplies the document of a caller; without a "
                + "ScimServiceCapabilities in its answer /ServiceProviderConfig returns HTTP 404.",
                null);
        }

        string?[] missing =
        [
            _channels is null
                ? nameof(ScimChannelExtensions.AddScimChannels)
                : null,
            _channels?.ServiceBase is null
                ? "ScimChannelsBuilder.ServiceBase"
                : null,
            _channels?.Capabilities is null
                ? "ScimChannelsBuilder.Capabilities"
                : null,
        ];

        var names = missing
            .OfType<string>()
            .ToArray();

        return names.Length == 0
            ? new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.Active,
                "/ServiceProviderConfig answers the callers of every configured channel.",
                null)
            : new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.MissingPrerequisite,
                "/ServiceProviderConfig returns HTTP 404 to every caller, because these settings are missing: "
                + string.Join(", ", names)
                + ".",
                "Set them in AddScimChannels, or register an IScimDiscoveryAccessResolver that supplies the service "
                + "base and the ScimServiceCapabilities.");
    }

    private ScimFeatureDiagnostic AnonymousServiceProviderConfig()
    {
        const string feature = "discovery.serviceProviderConfig.anonymous";

        // WHY: An anonymous caller has no channel, so the settings of the channels never describe the public view.
        return HasDiscoveryResolver
            ? new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.Active,
                "The registered IScimDiscoveryAccessResolver decides what an anonymous caller reads; when it "
                + "returns no access, /ServiceProviderConfig returns HTTP 404.",
                null)
            : new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.MissingPrerequisite,
                "/ServiceProviderConfig returns HTTP 404 to an anonymous caller, because no "
                + "IScimDiscoveryAccessResolver supplies a public view.",
                "Register an IScimDiscoveryAccessResolver that returns the public service base and "
                + "ScimServiceCapabilities for an anonymous caller.");
    }

    private ScimFeatureDiagnostic Collection(
        string feature,
        ScimDiscoveryEndpoint endpoint,
        string option
    ) => _mounted?.AllowsAnonymous(endpoint) switch
    {
        null => new ScimFeatureDiagnostic(
            feature,
            ScimFeatureState.MissingPrerequisite,
            $"No entry point has mapped /{endpoint} yet.",
            "Map the provider with MapScimProvider or MapScimDiscovery before the inspection."),
        false => new ScimFeatureDiagnostic(
            feature,
            ScimFeatureState.Active,
            $"/{endpoint} requires authentication.",
            null),
        true when HasDiscoveryResolver => new ScimFeatureDiagnostic(
            feature,
            ScimFeatureState.Active,
            $"/{endpoint} accepts anonymous callers; the registered IScimDiscoveryAccessResolver decides what they "
            + "read.",
            null),
        true => new ScimFeatureDiagnostic(
            feature,
            ScimFeatureState.MissingPrerequisite,
            $"{option} opens /{endpoint} to anonymous callers, but no IScimDiscoveryAccessResolver supplies a "
            + "public view.",
            "Register an IScimDiscoveryAccessResolver, or leave the endpoint to authenticated callers."),
    };

    private IEnumerable<ScimFeatureDiagnostic> DescribeChannels()
    {
        if (_channels is null)
        {
            yield return new ScimFeatureDiagnostic(
                "channels",
                ScimFeatureState.MissingPrerequisite,
                "The host does not register any channels, so every operation is refused.",
                "Register the channels with AddScimChannels.");

            yield break;
        }

        // WHY: The registry holds the channels of every AddScimChannels call, so a call without a channel is only
        // reported when no other call adds one.
        if (_channels.Channels.Count == 0)
        {
            yield return new ScimFeatureDiagnostic(
                "channels",
                ScimFeatureState.MissingPrerequisite,
                "AddScimChannels was called without adding a channel, so no caller maps to one.",
                "Add at least one channel in AddScimChannels. An IScimChannelResolver only selects a configured "
                + "channel.");
        }

        foreach (var entry in _channels.Channels)
        {
            yield return DescribeChannel(entry);
        }
    }

    /// <summary>Describes a channel with its profile, its prerequisites and the types it cannot create.</summary>
    private ScimFeatureDiagnostic DescribeChannel(
        ScimChannelEntry entry
    )
    {
        var channel = entry.Channel;
        var feature = "channel." + channel.Id;
        var reason = $"The channel serves {channel.Kind} input of tenant '{entry.TenantId}' with the profile "
            + $"{channel.CompatibilityProfile}.";

        if (channel is { CompatibilityProfile: ScimCompatibilityProfile.Entra, Kind: ScimChannelKind.Scim }
            && !_registrations.IsService(typeof(IScimEntraProfileVerifier)))
        {
            return new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.MissingPrerequisite,
                reason + " The Entra profile requires an IScimEntraProfileVerifier; every request returns HTTP 503.",
                "Register the store with AddScimResourceStore, which supplies the verifier.");
        }

        List<string> remedies = [];
        if (channel is { CompatibilityProfile: ScimCompatibilityProfile.Entra, Kind: ScimChannelKind.Scim })
        {
            remedies.Add(
                "Activate each connection of the channel; ScimSearchHosting.InspectAsync reads the stored activation.");
        }

        if (entry.Allows(ScimChannelOperations.Create))
        {
            foreach (var (type, attributes) in ScimChannelCreateRule
                .Missing(entry.Policy)
                .Where(item => item.Attributes.Length != 0))
            {
                reason += $" It cannot create {type.Name}, because no write grant covers "
                    + $"{string.Join(", ", attributes)}.";

                remedies.Add($"Grant the required attributes when the channel shall create {type.Name}.");
            }
        }

        return new ScimFeatureDiagnostic(
            feature,
            ScimFeatureState.Active,
            reason,
            remedies.Count == 0
                ? null
                : string.Join(" ", remedies));
    }
}
