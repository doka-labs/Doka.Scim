using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Provisioning;
using Doka.Scim.Protocol.Tests.Channels;

namespace Doka.Scim.Protocol.Tests.Provisioning;

public sealed class ScimProvisioningScopeChannelTests
{
    private static readonly ScimProvisioningScope s_tenant = new("tenant", "source", "actor");

    [Fact]
    public void WithChannel_ConfiguredIdOfTheLongestLength_BindsTheChannelThroughLaterPolicies()
    {
        // Arrange
        var channel = new string('c', 128);

        // Act
        var scope = s_tenant
            .WithChannel(channel, Configured(channel))
            .WithReadPolicy((_, _) => true)
            .WithServiceBase(new Uri("https://scim.example/scim/"));

        // Assert
        Assert.Equal(channel, scope.ChannelId);
    }

    [Fact]
    public void WithChannel_IdTheConfigurationDoesNotList_IsRejected()
    {
        // Act
        var failure = Record.Exception(() => s_tenant.WithChannel("unknown", Configured("scim")));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    /// <summary>Starts one channel of the tenant that reads and writes the user name.</summary>
    private static IScimChannelFields Configured(
        string channel
    ) => ScimChannelTesting.Fields(
        "tenant",
        new ScimChannel(
            channel,
            ScimChannelKind.Scim,
            ScimChannelOperations.Read,
            [],
            [new ScimChannelResourceGrant(ScimResourceTypeNames.User, ["userName"], ["userName"])])
        {
            TenantId = "tenant",
        });
}
