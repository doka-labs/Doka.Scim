namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

public sealed class ScimKdfCapacityTests
{
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EnterAsync_FullQueue_AnswersServiceUnavailableWhileTheEarlierCallerKeepsItsPlace()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity(queueLimit: 1, wait: TimeSpan.FromDays(1));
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
        // WHY: On a busy machine the next wait can also expire before the slot is returned. The caller then takes the
        // returned slot and tries again; a place that stayed taken would refuse every try.
        Exception? error;
        do
        {
            var next = capacity.EnterAsync(TestCancellationToken);
            capacity.Exit();
            error = await Record.ExceptionAsync(() => next);
            if (error is not null)
            {
                await capacity.EnterAsync(TestCancellationToken);
            }
        } while (error is not null);

        // Assert
        Assert.Null(error);
    }
}
