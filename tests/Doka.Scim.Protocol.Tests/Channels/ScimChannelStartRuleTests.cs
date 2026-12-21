using Doka.Scim.Protocol.Channels;

namespace Doka.Scim.Protocol.Tests.Channels;

public sealed class ScimChannelStartRuleTests
{
    [Fact]
    public void Compile_UnknownResourceType_ReportsTheType()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("Printer", ["displayName"]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("Channel 'hr': resource type 'Printer' is not in the catalog.", error);
    }

    [Theory]
    [InlineData("User", "favoriteColor")]
    [InlineData("User", "name.nickName")]
    [InlineData("User", ScimSchemaUris.EnterpriseUser + ":favoriteColor")]
    [InlineData("User", "employeeNumber")]
    [InlineData("Badge", ScimChannelTesting.BadgeSchema + ":color")]
    [InlineData("User", "emails[value eq \"a@example.com\"]")]
    public void Compile_UnknownFieldPath_ReportsThePath(
        string type,
        string path
    )
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant(type, [path]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal(
            $"Channel 'hr', resource type '{type}', field path '{path}': no attribute of the resource type has "
            + "this path.",
            error);
    }

    [Theory]
    [InlineData("groups")]
    [InlineData("meta.created")]
    [InlineData("groups[type eq \"direct\"]")]
    public void Compile_WriteGrantOnReadOnlyAttribute_ReportsThePath(
        string path
    )
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Patch,
            new ScimChannelResourceGrant("User", write: [path]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal(
            $"Channel 'hr', resource type 'User', field path '{path}': the attribute is readOnly and cannot be "
            + "granted for writing.",
            error);
    }

    [Fact]
    public void Compile_TypeValueGrantOnAttributeWithoutType_ReportsThePath()
    {
        // Arrange
        const string path = "name[type eq \"home\"]";
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant("User", [path]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal(
            $"Channel 'hr', resource type 'User', field path '{path}': a grant per type value needs a multi-valued "
            + "attribute with a 'type' sub-attribute.",
            error);
    }

    [Fact]
    public void Compile_DuplicateChannelId_ReportsTheId()
    {
        // Arrange
        var first = ScimChannelTesting.Channel("hr", ScimChannelOperations.Read);
        var second = new ScimChannel(
            "hr",
            ScimChannelKind.File,
            ScimChannelOperations.Patch,
            [ScimChannelCallerMatch.ByScheme("file", "sub", "import")],
            []);

        // Act
        var errors = ScimChannelTesting.Errors(first, second);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("Channel id 'hr' is declared more than once.", error);
    }

    [Fact]
    public void Compile_TwoChannelsWithIdenticalCallerMatch_ReportsBothChannels()
    {
        // Arrange
        var match = ScimChannelCallerMatch.ByIssuer("https://issuer.example", "azp", "client");
        var first = new ScimChannel("hr", ScimChannelKind.Scim, ScimChannelOperations.Read, [match], []);
        var second = new ScimChannel(
            "mail",
            ScimChannelKind.Rest,
            ScimChannelOperations.Patch,
            [ScimChannelCallerMatch.ByIssuer("https://issuer.example", "azp", "client")],
            []);

        // Act
        var errors = ScimChannelTesting.Errors(first, second);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("Channels 'hr' and 'mail' declare the same caller match.", error);
    }

    [Fact]
    public void Compile_SameClaimFromAnotherIssuer_IsNoIdenticalCallerMatch()
    {
        // Arrange
        var first = new ScimChannel(
            "hr",
            ScimChannelKind.Scim,
            ScimChannelOperations.Read,
            [ScimChannelCallerMatch.ByIssuer("https://one.example", "azp", "client")],
            []);

        var second = new ScimChannel(
            "mail",
            ScimChannelKind.Scim,
            ScimChannelOperations.Read,
            [ScimChannelCallerMatch.ByScheme("https://one.example", "azp", "client")],
            []);

        // Act
        var errors = ScimChannelTesting.Errors(first, second);

        // Assert
        Assert.Empty(errors);
    }

    [Fact]
    public void Compile_ChannelWithoutOperations_ReportsTheChannel()
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "hr",
            ScimChannelOperations.None,
            new ScimChannelResourceGrant("User", ["displayName"]));

        // Act
        var errors = ScimChannelTesting.Errors(channel);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal("Channel 'hr' allows no operation.", error);
    }
}
