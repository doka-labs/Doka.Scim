namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

public sealed class ScimKdfCapacityTests
{
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EnterAsync_FullQueue_AnswersServiceUnavailableWhileTheEarlierCallerKeepsItsPlace()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity(queueLimit: 1, wait: TimeSpan.FromMinutes(1));
        await capacity.EnterAsync(TestCancellationToken);
        var queued = capacity.EnterAsync(TestCancellationToken);

        // Act
        var refused = await Record.ExceptionAsync(() => capacity.EnterAsync(TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(refused)
                .Status);

        Assert.False(queued.IsCompleted);
        capacity.Exit();
        await queued;
    }

    [Fact]
    public async Task EnterAsync_ExpiredWait_AnswersServiceUnavailable()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity(queueLimit: 1, wait: TimeSpan.FromMilliseconds(1));
        await capacity.EnterAsync(TestCancellationToken);

        // Act
        var expired = await Record.ExceptionAsync(() => capacity.EnterAsync(TestCancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(expired)
                .Status);
    }

    [Fact]
    public async Task EnterAsync_AfterAnExpiredWait_LeavesThePlaceInTheQueueFree()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity(queueLimit: 1, wait: TimeSpan.FromSeconds(1));
        await capacity.EnterAsync(TestCancellationToken);
        Assert.NotNull(await Record.ExceptionAsync(() => capacity.EnterAsync(TestCancellationToken)));

        // Act
        var next = capacity.EnterAsync(TestCancellationToken);
        capacity.Exit();

        // Assert
        Assert.Null(await Record.ExceptionAsync(() => next));
    }
}
