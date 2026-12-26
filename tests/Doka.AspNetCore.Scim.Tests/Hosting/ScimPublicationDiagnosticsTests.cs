using Doka.AspNetCore.Scim.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimPublicationDiagnosticsTests
{
    private static readonly ScimResourceCatalog s_catalog = new([ScimIdentityResourceTypes.User]);

    [Fact]
    public void InspectPublication_FullOnlyTargetWithAWithheldAttribute_ListsIt()
    {
        // Arrange
        using var services = Build("userName", "title", "name");
        var target = Target("agreement-1", "title", "name.familyName");

        // Act
        var diagnostic = ScimProviderDiagnostics.InspectPublication(services, target, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal("setPublication.hr-feed.User", diagnostic.Feature);
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.StartsWith(
            "The Full-only agreement 'agreement-1' cannot represent a change of: name.familyName, title.",
            diagnostic.Reason,
            StringComparison.Ordinal);
    }

    [Fact]
    public void InspectPublication_ChangedAgreementReleasesTheAttribute_IsActive()
    {
        // Arrange
        using var services = Build("userName", "title");
        var target = Target("agreement-1", "title") with
        {
            Agreement = "agreement-2",
            AllowsField = (_, _) => true,
        };

        // Act
        var diagnostic = ScimProviderDiagnostics.InspectPublication(services, target, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(ScimFeatureState.Active, diagnostic.State);
        Assert.Contains("agreement-2", diagnostic.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void InspectPublication_ReadablePassword_ListsItBecauseNoEventCarriesIt()
    {
        // Arrange
        using var services = Build("userName", "password");

        // Act
        var diagnostic = ScimProviderDiagnostics.InspectPublication(
            services,
            Target("agreement-1"),
            ScimIdentityResourceTypes.User);

        // Assert
        Assert.Contains("a change of: password.", diagnostic.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void InspectPublication_WithheldAttributeOutsideTheChannel_IsActive()
    {
        // Arrange
        using var services = Build("userName");

        // Act
        var diagnostic = ScimProviderDiagnostics.InspectPublication(
            services,
            Target("agreement-1", "title"),
            ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(ScimFeatureState.Active, diagnostic.State);
    }

    [Fact]
    public void InspectPublication_NoticeFallbackWithAWithheldAttribute_IsActive()
    {
        // Arrange
        using var services = Build("userName", "title");
        var target = Target("agreement-1", "title") with { Mode = ScimPublicationMode.FullWithNoticeFallback };

        // Act
        var diagnostic = ScimProviderDiagnostics.InspectPublication(services, target, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(ScimFeatureState.Active, diagnostic.State);
    }

    [Fact]
    public void InspectPublication_FeedWithoutAChannel_ReportsTheMissingBinding()
    {
        // Arrange
        using var services = Build("userName");
        var target = Target("agreement-1");
        var feed = target.Grant.Feed with { FeedId = "other" };

        // Act
        var diagnostic = ScimProviderDiagnostics.InspectPublication(
            services,
            target with { Grant = target.Grant with { Feed = feed } },
            ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(ScimFeatureState.MissingPrerequisite, diagnostic.State);
        Assert.Contains("'other'", diagnostic.Reason, StringComparison.Ordinal);
    }

    private static ScimPublicationTarget Target(
        string agreement,
        params string[] withheld
    ) => new(
        new ScimSetFeedGrant(
            new ScimSetFeed(
                new ScimProvisioningScope("default", "default", "publisher"),
                "hr-feed",
                "1",
                "issuer",
                "audience",
                "receiver"),
            new SymmetricSecurityKey(new byte[32])),
        agreement,
        _ => true,
        (_, path) => !withheld.Contains(path),
        _ => true,
        ScimPublicationMode.Full);

    private static ServiceProvider Build(
        params string[] read
    )
    {
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddScimProvider();
        collection.AddScimChannels(
            s_catalog,
            channels =>
            {
                channels.Add(
                    new ScimChannel(
                        "hr",
                        ScimChannelKind.Scim,
                        ScimChannelOperations.Read,
                        [],
                        [new ScimChannelResourceGrant("User", read)]));

                channels.AddFeed("hr-feed", "hr");
            });

        return collection.BuildServiceProvider();
    }
}
