namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>The access observations of the pushes that the provider sends and of the polls it makes.</summary>
public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task SendNext_ConfirmedEvent_RecordsOneAcceptedPush()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        AnswerPushes(host, 202, null);
        var id = await host.PublishAsync("account", "action", "/Users/secret-1", cancellationToken);

        // Act
        await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        var push = Assert.Single(Deliveries(host));
        Assert.Equal(("Push", "Accepted", 202), (push.Operation, push.Outcome, push.HttpStatus));
        Assert.Equal(("normal", "source", "actor", true), (push.Tenant, push.Source, push.Actor, push.Authenticated));

        var record = JsonSerializer.Serialize(push);
        Assert.DoesNotContain("secret-1", record, StringComparison.Ordinal);
        Assert.DoesNotContain(id, record, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400, "Rejected")]
    [InlineData(403, "Denied")]
    [InlineData(503, "TechnicalFailure")]
    public async Task SendNext_AnswerOtherThan202_RecordsTheStatusOfTheReceiver(
        int status,
        string outcome
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        AnswerPushes(host, status, null);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);

        // Act
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        var push = Assert.Single(Deliveries(host));
        Assert.Equal((outcome, status), (push.Outcome, push.HttpStatus));
    }

    [Fact]
    public async Task SendNext_UnreachableReceiver_RecordsATechnicalFailureWithoutAStatus()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        using var closed = new ClosedPort();
        host.Authority.Endpoint = closed.Endpoint;

        // Act
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        var push = Assert.Single(Deliveries(host));
        Assert.Equal(("TechnicalFailure", null), (push.Outcome, push.HttpStatus));
    }

    [Fact]
    public async Task SendNext_DisclosureWithholdsTheEvent_RecordsADeniedPush()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.DisclosureRevision = "narrower";

        // Act
        await ArrangeRefusalAsync(() => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken), 403);

        // Assert
        var push = Assert.Single(Deliveries(host));
        Assert.Equal(("Denied", null), (push.Outcome, push.HttpStatus));
    }

    [Fact]
    public async Task SendNext_NothingToSend_RecordsNoPush()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.Empty(Deliveries(host));
    }

    [Fact]
    public async Task SendNext_AuditConsumerFails_StillConfirmsTheEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        AnswerPushes(host, 202, null);
        host.Audit.Fails = true;
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);

        // Assert
        Assert.True(sent);
        Assert.NotNull((await PushStateAsync(host, id, cancellationToken)).Acknowledged);
        Assert.Contains(host.Log.Entries, entry => entry.EventId == 1600);
    }

    [Fact]
    public async Task Collect_PendingEvent_RecordsOneCompletedCollection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);

        // Act
        await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);

        // Assert
        var poll = Assert.Single(Deliveries(host));
        Assert.Equal(("Collect", "Completed", 200), (poll.Operation, poll.Outcome, poll.HttpStatus));
        Assert.Equal(("normal", "source", "actor"), (poll.Tenant, poll.Source, poll.Actor));
    }

    [Fact]
    public async Task Collect_PeerRefusesThePoll_RecordsTheStatusOfThePeer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.PollHandler = http =>
        {
            http.Response.StatusCode = 403;

            return Task.CompletedTask;
        };

        // Act
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken));

        // Assert
        var poll = Assert.Single(Deliveries(host));
        Assert.Equal(("Denied", 403), (poll.Outcome, poll.HttpStatus));
    }

    private static ScimAccessObservation[] Deliveries(
        SetHost host
    ) => host
        .Audit
        .Observations
        .Where(entry => entry.Origin == ScimAccessOrigin.Delivery)
        .ToArray();
}
