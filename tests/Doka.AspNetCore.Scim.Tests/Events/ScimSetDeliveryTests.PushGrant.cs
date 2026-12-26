namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>A push uses the grant and the disclosure that hold when it is sent, not those of the publication.</summary>
public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData("withdrawn", 404)]
    [InlineData("disclosure", 403)]
    public async Task SendNext_GrantChangedAfterThePublication_SendsNothing(
        string change,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var requests = AnswerPushes(host, 202, null);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        ChangePushGrant(host.Authority, change);

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.Equal(
            status,
            Assert.IsType<ScimProtocolException>(failure, exactMatch: false)
                .Status);

        Assert.Equal(0, requests.Count);
        await AssertNotDeliveredAsync(host, id, original, cancellationToken);
    }

    // WHY: The refused transmission used up its lease, so an event that the current disclosure withholds stops at once
    // instead of being retried without an end.
    [Fact]
    public async Task SendNext_DisclosureChangedAfterThePublication_BlocksTheEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.DisclosureRevision = "narrower";

        // Act
        await ArrangeRefusalAsync(() => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken), 403);

        // Assert
        var state = await PushStateAsync(host, id, cancellationToken);
        Assert.Equal(
            (ScimPushResult.Blocked, ScimPushFailure.NotSent),
            (Assert.NotNull(state.Outcome), Assert.NotNull(state.Failure)));

        Assert.True(state.Blocked);
    }

    [Theory]
    [InlineData("withdrawn", 404, ScimPushResult.Blocked)]
    [InlineData("disclosure", 409, ScimPushResult.Transient)]
    public async Task SendNext_GrantChangedBetweenTheLeaseAndTheTransmission_SendsNothing(
        string change,
        int status,
        ScimPushResult outcome
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var authority = host.Authority;
        var requests = AnswerPushes(host, 202, null);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        var resolved = 0;
        authority.ResolvingTransmission = () =>
        {
            if (++resolved == 2)
            {
                ChangePushGrant(authority, change);
            }
        };

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.Equal(
            status,
            Assert.IsType<ScimProtocolException>(failure, exactMatch: false)
                .Status);

        Assert.Equal(outcome, (await PushStateAsync(host, id, cancellationToken)).Outcome);
        Assert.Equal(0, requests.Count);
        await AssertNotDeliveredAsync(host, id, original, cancellationToken);
    }

    [Theory]
    [InlineData("withdrawn", 404)]
    [InlineData("disclosure", 403)]
    public async Task SendNext_GrantChangedBeforeADueRetry_SendsNothingMore(
        string change,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var requests = AnswerPushes(host, 503, null);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        await ArrangeFailureAsync<HttpRequestException>(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        host.Clock.Advance(TimeSpan.FromSeconds(2));
        ChangePushGrant(host.Authority, change);

        // Act
        var failure = await Record.ExceptionAsync(()
            => host.Transport.SendNextAsync(host.Actor, "account", cancellationToken));

        // Assert
        Assert.Equal(
            status,
            Assert.IsType<ScimProtocolException>(failure, exactMatch: false)
                .Status);

        Assert.Equal(1, requests.Count);
        await AssertNotDeliveredAsync(host, id, original, cancellationToken);
    }

    private static void ChangePushGrant(
        Authority authority,
        string change
    )
    {
        if (change == "disclosure")
        {
            authority.DisclosureRevision = "narrower";
        }
        else
        {
            authority.Withdrawn = (_, operation) => operation == ScimSetFeedOperation.Transmit;
        }
    }

    /// <summary>Asserts that the event has no acknowledgment and that the stored original is the same.</summary>
    private static async Task AssertNotDeliveredAsync(
        SetHost host,
        string id,
        string original,
        CancellationToken cancellationToken
    )
    {
        Assert.Null((await PushStateAsync(host, id, cancellationToken)).Acknowledged);
        host.Authority.DisclosureRevision = null;
        Assert.Equal(original, await host.OriginalAsync("account", id, cancellationToken));
    }
}
