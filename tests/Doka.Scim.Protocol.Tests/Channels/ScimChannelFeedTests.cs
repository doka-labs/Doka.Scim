using Doka.Scim.Protocol.Channels;
using Microsoft.Extensions.Options;

namespace Doka.Scim.Protocol.Tests.Channels;

public sealed class ScimChannelFeedTests
{
    [Fact]
    public void Start_FeedBoundToAConfiguredChannel_Succeeds()
    {
        // Arrange
        var configuration = Configuration(Channel("hr", "tenant"));
        configuration.Feeds.Add(("events", "hr"));

        // Act
        var failure = Record.Exception(() => new ScimChannelRegistry(Options.Create(configuration)));

        // Assert
        Assert.Null(failure);
    }

    [Fact]
    public void Start_FeedBoundToAnUnknownChannel_Fails()
    {
        // Arrange
        var configuration = Configuration(Channel("hr", "tenant"));
        configuration.Feeds.Add(("events", "payroll"));

        // Act
        var failure = Assert.Throws<OptionsValidationException>(()
            => new ScimChannelRegistry(Options.Create(configuration)));

        // Assert
        Assert.Contains("SET feed 'events' is bound to channel 'payroll', which is not configured.", failure.Failures);
    }

    [Fact]
    public void Start_FeedBoundToTwoChannelsOfOneTenant_Fails()
    {
        // Arrange
        var configuration = Configuration(Channel("hr", "tenant"), Channel("payroll", "tenant"));
        configuration.Feeds.Add(("events", "hr"));
        configuration.Feeds.Add(("events", "payroll"));

        // Act
        var failure = Assert.Throws<OptionsValidationException>(()
            => new ScimChannelRegistry(Options.Create(configuration)));

        // Assert
        Assert.Contains(
            "SET feed 'events' of tenant 'tenant' is bound to channels 'hr' and 'payroll'.",
            failure.Failures);
    }

    [Fact]
    public void Start_OneFeedIdBoundToChannelsOfTwoTenants_Succeeds()
    {
        // Arrange
        var configuration = Configuration(Channel("hr", "first"), Channel("payroll", "second"));
        configuration.Feeds.Add(("events", "hr"));
        configuration.Feeds.Add(("events", "payroll"));

        // Act
        var failure = Record.Exception(() => new ScimChannelRegistry(Options.Create(configuration)));

        // Assert
        Assert.Null(failure);
    }

    private static ScimChannel Channel(
        string id,
        string tenant
    ) => new(
        id,
        ScimChannelKind.Scim,
        ScimChannelOperations.Read,
        [ScimChannelCallerMatch.ByIssuer("issuer", "azp", id)],
        [new ScimChannelResourceGrant("User", ["userName"])]) { TenantId = tenant };

    private static ScimChannelConfiguration Configuration(
        params ScimChannel[] channels
    )
    {
        var configuration = new ScimChannelConfiguration();
        configuration.Entries.AddRange(channels.Select(channel => (ScimChannelTesting.Catalog, channel)));

        return configuration;
    }
}
