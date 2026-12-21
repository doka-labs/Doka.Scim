using Doka.Scim.Protocol.Discovery;

namespace Doka.Scim.Protocol.Tests.Discovery;

public sealed partial class ScimServiceCapabilitiesTests
{
    [Theory]
    [InlineData(false, "", "Basic", "Use an account credential.")]
    [InlineData(false, "httpbasic", " ", "Use an account credential.")]
    [InlineData(false, "httpbasic", "Basic", "")]
    [InlineData(true, "httpbasic", "Basic", "Use an account credential.")]
    public void Constructor_NoSchemeOrASchemeWithoutTypeNameOrDescription_ThrowsArgumentException(
        bool empty,
        string type,
        string name,
        string description
    )
    {
        // Arrange
        ScimAuthenticationScheme[] schemes = empty
            ? []
            : [new ScimAuthenticationScheme(type, name, description)];

        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities(schemes));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error);
        Assert.Equal("authenticationSchemes", failure.ParamName);
        Assert.StartsWith(
            "Supply accepted authentication mechanisms with their type, name and description.",
            failure.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ToDocument_SchemeWithTypeNameAndDescriptionOnly_PublishesTheThreeRequiredMembers()
    {
        // Arrange
        var config = new ScimServiceCapabilities([new ScimAuthenticationScheme("oauth2", "OAuth", "Use a token.")]);

        // Act
        var document = config.ToDocument(s_location);

        // Assert
        var scheme = Assert
            .IsType<JsonNode>(
                Assert.Single(
                    Assert
                        .IsType<JsonNode>(document["authenticationSchemes"], exactMatch: false)
                        .AsArray()),
                exactMatch: false)
            .AsObject();

        Assert.Equal(
            ["description", "name", "type"],
            scheme
                .Select(member => member.Key)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            "oauth2",
            Assert
                .IsType<JsonNode>(scheme["type"], exactMatch: false)
                .GetValue<string>());
    }
}
