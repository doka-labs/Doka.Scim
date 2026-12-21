namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task PostPoll_WithoutMaxEvents_DeliversEveryPendingEventAboveTheHostItemLimit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var limit = await ArrangeOneEventOverTheHostLimitAsync(host, cancellationToken);

        // Act
        using var result = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken);
        using var page = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(
            limit + 1,
            page
                .RootElement
                .GetProperty("sets")
                .GetPropertyCount());

        Assert.False(page.RootElement.TryGetProperty("moreAvailable", out _));
    }

    [Fact]
    public async Task PostPoll_MaxEventsBelowThePendingEvents_DeliversThatManyAndSignalsMore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var oldest = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await host.PublishAsync("account", "action", "/Users/2", cancellationToken);

        // Act
        using var result = await host.PostJsonAsync(
            PollPath,
            """{"maxEvents":1,"returnImmediately":true}""",
            cancellationToken);

        using var page = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(
            oldest,
            Assert.Single(
                    page
                        .RootElement
                        .GetProperty("sets")
                        .EnumerateObject())
                .Name);

        Assert.True(
            page
                .RootElement
                .GetProperty("moreAvailable")
                .GetBoolean());
    }
}
