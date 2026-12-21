using Doka.Scim.Protocol.Channels;

namespace Doka.Scim.Protocol.Tests.Channels;

public sealed class ScimChannelBasicAuthenticationTests
{
    [Theory]
    [InlineData(ScimCompatibilityProfile.Default)]
    [InlineData(ScimCompatibilityProfile.Entra)]
    public void Compile_BasicAuthenticationWithoutTheOktaProfile_ReportsTheChannel(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var channel = WithBasic(profile);

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Equal("Channel 'hr' accepts Basic authentication without the Okta profile.", Assert.Single(errors));
    }

    [Fact]
    public void Compile_BasicAuthenticationOfAnOktaChannel_ReportsNothing()
    {
        // Arrange
        var channel = WithBasic(ScimCompatibilityProfile.Okta);

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        Assert.Empty(errors);
    }

    private static ScimChannel WithBasic(
        ScimCompatibilityProfile profile
    )
    {
        var template = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", ["displayName"]));

        return new ScimChannel(template.Id, template.Kind, template.Operations, template.CallerMatches, template.Grants)
        {
            CompatibilityProfile = profile,
            AcceptBasicAuthentication = true,
        };
    }
}
