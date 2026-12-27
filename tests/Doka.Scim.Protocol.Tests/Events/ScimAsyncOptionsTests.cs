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

    [Theory]
    [InlineData(0, 300)]
    [InlineData(-1, 300)]
    [InlineData(5, 4)]
    public void Validate_RetryDelaysThatLeaveNoWindow_Throws(
        int seconds,
        int maximumSeconds
    )
    {
        // Arrange
        var options = new ScimAsyncOptions
        {
            RetryDelay = TimeSpan.FromSeconds(seconds),
            MaximumRetryDelay = TimeSpan.FromSeconds(maximumSeconds),
        };

        // Act
        var error = Record.Exception(options.Validate);

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public void RetryWindow_Defaults_DoublesFromFiveSecondsToFiveMinutes()
    {
        // Arrange
        var options = new ScimAsyncOptions();

        // Act
        var windows = Enumerable
            .Range(1, 9)
            .Select(attempt => options.RetryWindow(attempt)
                .TotalSeconds)
            .ToArray();

        // Assert
        Assert.Equal([5, 10, 20, 40, 80, 160, 300, 300, 300], windows);
    }

    [Fact]
    public void RetryWindow_LongestMaximumAfterManyAttempts_StopsAtTheMaximum()
    {
        // Arrange
        var options = new ScimAsyncOptions { MaximumRetryDelay = TimeSpan.MaxValue };

        // Act
        var window = options.RetryWindow(int.MaxValue);

        // Assert
        Assert.Equal(TimeSpan.MaxValue, window);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(4, 7)]
    [InlineData(5, 9)]
    public void RetryWindow_FewTicks_NeverExceedsTheMaximum(
        long delay,
        long maximum
    )
    {
        // Arrange
        var options = new ScimAsyncOptions
        {
            RetryDelay = TimeSpan.FromTicks(delay),
            MaximumRetryDelay = TimeSpan.FromTicks(maximum),
        };

        // Act
        var window = options.RetryWindow(2);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(Math.Min(2 * delay, maximum)), window);
    }

    [Theory]
    [InlineData(1, 0d, 1)]
    [InlineData(1, 1d, 1)]
    [InlineData(2, 0d, 1)]
    [InlineData(3, 0d, 2)]
    [InlineData(3, 1d, 3)]
    [InlineData(5, 0d, 3)]
    [InlineData(5, 1d, 5)]
    [InlineData(long.MaxValue, 0d, long.MaxValue / 2 + 1)]
    [InlineData(long.MaxValue, 1d, long.MaxValue)]
    public void RetryWait_OddWindow_StaysBetweenHalfOfItAndTheWhole(
        long window,
        double jitter,
        long expected
    )
    {
        // Arrange
        var options = new ScimAsyncOptions
        {
            RetryDelay = TimeSpan.FromTicks(window),
            MaximumRetryDelay = TimeSpan.FromTicks(window),
        };

        // Act
        var wait = options.RetryWait(1, jitter);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(expected), wait);
    }
}
