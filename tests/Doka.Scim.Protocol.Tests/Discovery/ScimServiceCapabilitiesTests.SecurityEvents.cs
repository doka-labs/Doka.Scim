using Doka.Scim.Protocol.Discovery;

namespace Doka.Scim.Protocol.Tests.Discovery;

public sealed partial class ScimServiceCapabilitiesTests
{
    [Theory]
    [InlineData("NONE", "none")]
    [InlineData("Long", "long")]
    [InlineData("rEqUeSt", "request")]
    [InlineData("request", "request")]
    public void ToDocument_AsyncModeInAnyCase_PublishesItsDefinedValue(
        string configured,
        string published
    )
    {
        // Arrange
        var config = new ScimServiceCapabilities([s_bearer], asyncRequest: configured);

        // Act
        var document = config.ToDocument(s_location);

        // Assert
        Assert.Equal(
            published,
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(document["securityEvents"], exactMatch: false)["asyncRequest"],
                    exactMatch: false)
                .GetValue<string>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("sometimes")]
    [InlineData("requests")]
    [InlineData("long ")]
    public void Constructor_AsyncModeOutsideTheDefinedValues_ThrowsArgumentException(
        string configured
    )
    {
        // Act
        var error = Record.Exception(() => new ScimServiceCapabilities([s_bearer], asyncRequest: configured));

        // Assert
        var rejection = Assert.IsType<ArgumentException>(error);
        Assert.Equal("asyncRequest", rejection.ParamName);
        Assert.StartsWith("Unknown asynchronous request mode.", rejection.Message, StringComparison.Ordinal);
    }
}
