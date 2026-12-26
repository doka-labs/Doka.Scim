namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Reports which optional provider capabilities the registrations of the host activate.</summary>
[PublicAPI]
public static class ScimProviderDiagnostics
{
    /// <summary>
    ///     Describes every switchable capability, the access to discovery and the profile of each channel as active,
    ///     explicitly disabled or missing a prerequisite, with the reason and the remedy. Resolves no host contract.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Registered options hold a value the provider cannot honor.
    /// </exception>
    /// <exception cref="OptionsValidationException">The configured channels are invalid.</exception>
    public static IReadOnlyList<ScimFeatureDiagnostic> Inspect(
        IServiceProvider services
    )
    {
        ArgumentNullException.ThrowIfNull(services);

        return
        [
            .. ScimFeatureActivation
                .For(services)
                .Describe(),
            .. new ScimServiceDiagnostics(services).Describe(),
        ];
    }

    /// <summary>
    ///     Checks whether a Full-only publication target can represent every change of a resource type. Call it when
    ///     the host sets up a feed and after each change of its agreement or grants.
    /// </summary>
    /// <returns>
    ///     The capability <c>setPublication.{feed}.{type}</c>. It misses a prerequisite when changes of an attribute
    ///     would block the feed; the reason lists these attributes.
    /// </returns>
    public static ScimFeatureDiagnostic InspectPublication(
        IServiceProvider services,
        ScimPublicationTarget target,
        ScimResourceTypeDefinition type
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(type);

        var feed = target.Grant.Feed;
        var feature = $"setPublication.{feed.FeedId}.{type.Name}";
        ScimChannelResourcePolicy? channel = null;
        if (ScimChannelRegistry.Of(services) is { } channels)
        {
            if (channels.FindFeed(feed) is not { } entry)
            {
                return new ScimFeatureDiagnostic(
                    feature,
                    ScimFeatureState.MissingPrerequisite,
                    $"The feed '{feed.FeedId}' is not bound to a configured channel of its tenant.",
                    "Bind the feed with ScimChannelsBuilder.AddFeed.");
            }

            channel = entry.Policy.For(type);
            if (channel is null)
            {
                return new ScimFeatureDiagnostic(
                    feature,
                    ScimFeatureState.ExplicitlyDisabled,
                    $"The channel of the feed has no grant for {type.Name}, so the feed receives no change of it.",
                    "Grant the resource type to the channel to publish its changes.");
            }
        }

        if (target.Mode != ScimPublicationMode.Full)
        {
            return new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.Active,
                $"The agreement '{target.Agreement}' publishes a Notice for a change without a Full event.",
                null);
        }

        var withheld = ScimPublicationCoverage
            .Withheld(target, type, channel)
            .ToArray();

        return withheld.Length == 0
            ? new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.Active,
                $"The agreement '{target.Agreement}' releases every attribute a client can change.",
                null)
            : new ScimFeatureDiagnostic(
                feature,
                ScimFeatureState.MissingPrerequisite,
                $"The Full-only agreement '{target.Agreement}' cannot represent a change of: "
                + $"{string.Join(", ", withheld)}. Such a change blocks the feed.",
                "Release these attributes to the recipient, remove them from the read grants of the feed's channel, or "
                + "agree on FullWithNoticeFallback.");
    }
}
