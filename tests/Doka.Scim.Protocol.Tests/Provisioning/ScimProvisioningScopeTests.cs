using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Provisioning;

/// <summary>The trusted identity that every write, and so every device creator, comes from.</summary>
public sealed class ScimProvisioningScopeTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_ActorIsBlank_ThrowsArgumentException(
        string actor
    )
    {
        // Act
        var failure = Record.Exception(() => new ScimProvisioningScope("tenant", "source", actor));

        // Assert
        Assert.Equal(
            "actorId",
            Assert.IsType<ArgumentException>(failure)
                .ParamName);
    }
}
