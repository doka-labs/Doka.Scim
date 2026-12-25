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
    public async Task PostPoll_WithoutMaxEventsAboveTheByteLimit_EndsThePageAndSignalsMore()
    {
        // Arrange
        const int pending = 5;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(
            QueryTrackingBehavior.TrackAll,
            new ScimSetTransportOptions { MaximumBytes = 1500 },
            cancellationToken);

        for (var index = 0; index < pending; index++)
        {
            await host.PublishAsync("account", "action", $"/Users/{index}", cancellationToken);
        }

        // Act
        using var result = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken);
        using var page = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.InRange(
            page
                .RootElement
                .GetProperty("sets")
                .GetPropertyCount(),
            1,
            pending - 1);

        Assert.True(
            page
                .RootElement
                .GetProperty("moreAvailable")
                .GetBoolean());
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

    // WHY: The omitted maximum lifts the limit of the caller, not the size limit of the server. The caller learns
    // that further events wait and polls again.
    // https://www.rfc-editor.org/rfc/rfc8936#section-2.2
    [Fact]
    public async Task PostPoll_WithoutMaxEventsAboveTheSizeLimit_DeliversAPageAndSignalsMore()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(
            new ScimSetTransportOptions { MaximumBytes = 3000 },
            cancellationToken);

        const int published = 10;
        for (var index = 0; index < published; index++)
        {
            await host.PublishAsync("account", "action-" + index, "/Users/" + index, cancellationToken);
        }

        // Act
        using var result = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken);
        using var page = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.InRange(
            page
                .RootElement
                .GetProperty("sets")
                .GetPropertyCount(),
            1,
            published - 1);

        Assert.True(
            page
                .RootElement
                .GetProperty("moreAvailable")
                .GetBoolean());
    }
}
