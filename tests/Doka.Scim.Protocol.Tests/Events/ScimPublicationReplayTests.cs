using Doka.Scim.Protocol.Events;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimPublicationReplayTests
{
    [Theory]
    [InlineData(400)]
    [InlineData(403)]
    [InlineData(503)]
    public void IsReplayRefusal_StatusOfARefusedChange_ReturnsTrue(
        int status
    )
    {
        // Arrange
        var error = new ScimProtocolException(status, null, "refused");

        // Act
        var refused = ScimPublicationState.IsReplayRefusal(error);

        // Assert
        Assert.True(refused);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(409)]
    [InlineData(500)]
    public void IsReplayRefusal_StatusTheReplayNeverRaises_ReturnsFalse(
        int status
    )
    {
        // Arrange
        var error = new ScimProtocolException(status, null, "defect");

        // Act
        var refused = ScimPublicationState.IsReplayRefusal(error);

        // Assert
        Assert.False(refused);
    }
}
