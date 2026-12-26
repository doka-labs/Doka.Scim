using Doka.Scim.Protocol.Async;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimAsyncOptionsTests
{
    [Theory]
    [InlineData("threshold")]
    [InlineData("wait")]
    [InlineData("maximum")]
    public void Validate_WaitOutsideItsRange_Throws(
        string value
    )
    {
        // Arrange
        var options = value switch
        {
            "threshold" => new ScimAsyncOptions { LongThreshold = TimeSpan.FromTicks(-1) },
            "wait" => new ScimAsyncOptions { WaitWithoutPreference = TimeSpan.FromTicks(-1) },
            _ => new ScimAsyncOptions { MaximumWait = TimeSpan.Zero },
        };

        // Act
        var error = Record.Exception(options.Validate);

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }
}
