using System.Collections.Immutable;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData("rolled-back", true, 1, 0)]
    [InlineData("one", true, 1, 2)]
    [InlineData("two", false, 2, 3)]
    public async Task PublishConfirmedLifecycle_EffectNotYetCommittedByTheApplication_ThrowsProtocolError(
        string signal,
        bool active,
        long sequence,
        int steps
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(steps, cancellationToken);
        await using var uncommitted = await ledger.StageAsync(active, signal, sequence, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ledger.SignalAsync(signal, cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_EffectRolledBackByTheApplication_ThrowsProtocolError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(1, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ledger.SignalAsync("rolled-back", cancellationToken));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_FeedWithoutPublisherCredentials_ThrowsInvalidOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(4, cancellationToken);
        host.Authority.CanSign = false;

        // Act
        var error = await Record.ExceptionAsync(() => ledger.SignalAsync("one", cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_LaterEffectBeforeItsPredecessorWasPublished_Throws409()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(5, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ledger.SignalAsync("two", cancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_EffectOfAnotherTenant_Throws404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(6, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ledger.SignalAsync("one", "other-tenant", cancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_SameSignalConcurrently_ReturnsOneEventId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(7, cancellationToken);

        // Act
        var concurrent = await Task.WhenAll(
            ledger.SignalAsync("one", cancellationToken),
            ledger.SignalAsync("one", cancellationToken));

        // Assert
        Assert.Equal(concurrent[0], concurrent[1]);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_NextEffect_ReturnsAnotherEventId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(8, cancellationToken);

        // Act
        var second = await ledger.SignalAsync("two", cancellationToken);

        // Assert
        Assert.NotEqual(ledger.First, second);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_SignalAlreadyPublished_ReturnsItsEventId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(9, cancellationToken);

        // Act
        var repeated = await ledger.SignalAsync("one", cancellationToken);

        // Assert
        Assert.Equal(ledger.First, repeated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Publish_LifecycleTransitionWithoutAConfirmedEffect_Throws409(
        bool preSigned
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(
            preSigned
                ? 11
                : 10,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ledger.PublishUnconfirmedAsync(preSigned, cancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [InlineData(false, "txn-one", "activate")]
    [InlineData(true, "txn-two", "deactivate")]
    public async Task Recover_ConfirmedLifecycleEvent_CarriesTheApplicationTransactionSubjectAndEffectTime(
        bool second,
        string transaction,
        string name
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(12, cancellationToken);
        var eventId = second
            ? ledger.Second
            : ledger.First;

        // Act
        var token = await host.Feeds.RecoverAsync(host.Actor, "account", false, eventId, cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(
            Assert.IsType<string>(token, exactMatch: false),
            "issuer",
            "audience",
            host.Key);

        // Assert
        Assert.Equal(eventId, Text(claims, "jti"));
        Assert.Equal(transaction, Text(claims, "txn"));
        Assert.Equal("/Users/1", SubjectUri(claims));
        Assert.Equal(
            (ledger.EffectTime.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / (decimal)TimeSpan.TicksPerSecond,
            claims
                .GetProperty("toe")
                .GetDecimal());

        var transition = Assert.Single(
            claims
                .GetProperty("events")
                .EnumerateObject());

        Assert.Equal("urn:ietf:params:scim:event:prov:" + name, transition.Name);
        Assert.Empty(transition.Value.EnumerateObject());
    }

    [Fact]
    public async Task Purge_ConfirmedLifecycleEventsAfterTheirAcknowledgment_RemovesBothOriginals()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(12, cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Publish, cancellationToken)).Feed;

        // Act
        var delivered = await host.Sets.DeliverAsync(feed, 10, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        await host.Sets.ConfirmAsync(
            feed,
            new ScimSetPoll(0, true, [ledger.First, ledger.Second], ImmutableDictionary<string, string>.Empty),
            cancellationToken);

        var purged = await host.Sets.PurgeAsync(TimeSpan.Zero, 10, cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "account", false, ledger.First, cancellationToken);

        // Assert
        Assert.Equal(2, delivered.Items.Count);
        Assert.Equal(2, purged);
        Assert.Null(original);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_SignalWhoseEventWasPurged_ReturnsItsEventIdWithoutSigningOrDelivery()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(13, cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Publish, cancellationToken)).Feed;
        host.Authority.CanSign = false;

        // Act
        var repeated = await ledger.SignalAsync("one", cancellationToken);
        var delivered = await host.Sets.DeliverAsync(feed, 10, IScimSetStore.DefaultMaximumBytes, cancellationToken);

        // Assert
        Assert.Equal(ledger.First, repeated);
        Assert.Empty(delivered.Items);
    }

    [Fact]
    public async Task PublishConfirmedLifecycle_EffectTimeChangedAfterItsPublication_Throws409()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await using var ledger = await EffectLedger.StartAsync(host, cancellationToken);
        await ledger.ArrangeAsync(14, cancellationToken);
        ledger.EffectTime = ledger.EffectTime.AddSeconds(1);

        // Act
        var error = await Record.ExceptionAsync(() => ledger.SignalAsync("one", cancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }
}
