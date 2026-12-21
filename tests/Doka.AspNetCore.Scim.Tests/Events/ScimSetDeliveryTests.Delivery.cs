using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task SendNext_PublishedEvent_DeliversItOnceToTheReceivingTenantOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);

        // Act
        var first = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);
        var second = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);
        var outgoing = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);
        var received = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);
        var foreign = await host.Feeds.RecoverAsync(
            Authority.Principal("other-tenant"),
            "account",
            true,
            id,
            cancellationToken);

        // Assert
        Assert.True(first);
        Assert.False(second);
        Assert.NotNull(outgoing);
        Assert.Equal(outgoing, received);
        Assert.Null(foreign);
    }

    [Fact]
    public async Task Collect_PublishedEvent_DeliversItOnceToTheReceivingTenantOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);

        // Act
        var first = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);
        var second = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);
        var outgoing = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);
        var received = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);
        var foreign = await host.Feeds.RecoverAsync(
            Authority.Principal("other-tenant"),
            "account",
            true,
            id,
            cancellationToken);

        // Assert
        Assert.Equal(1, first);
        Assert.Equal(0, second);
        Assert.NotNull(outgoing);
        Assert.Equal(outgoing, received);
        Assert.Null(foreign);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostPush_EventAlreadyReceived_Returns202WithoutContent(
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var outgoing = await ArrangeDeliveredAsync(host, push, id, cancellationToken);

        // Act
        using var result = await host.PostSetAsync(outgoing, cancellationToken);
        var content = await result.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, result.StatusCode);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Purge_AcknowledgedOriginalInsideTheRecoveryWindow_KeepsTheOriginal(
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var outgoing = await ArrangeDeliveredAsync(host, push, id, cancellationToken);
        using (var duplicate = await host.PostSetAsync(outgoing, cancellationToken))
        {
            duplicate.EnsureSuccessStatusCode();
        }

        await host.PublishAsync("account", "other", "/Users/2", cancellationToken);
        var recoveryWindow = new ScimSetTransportOptions().RecoveryWindow;
        host.Clock.Advance(TimeSpan.FromDays(6));

        // Act
        var purged = await host.Sets.PurgeAsync(recoveryWindow, 10, cancellationToken);
        var retained = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.Equal(0, purged);
        Assert.Equal(outgoing, retained);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Purge_AcknowledgedOriginalPastTheRecoveryWindow_RemovesOnlyThatOutgoingOriginal(
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var outgoing = await ArrangeDeliveredAsync(host, push, id, cancellationToken);
        using (var duplicate = await host.PostSetAsync(outgoing, cancellationToken))
        {
            duplicate.EnsureSuccessStatusCode();
        }

        var pending = await host.PublishAsync("account", "other", "/Users/2", cancellationToken);
        var recoveryWindow = new ScimSetTransportOptions().RecoveryWindow;
        host.Clock.Advance(TimeSpan.FromDays(6));
        await host.Sets.PurgeAsync(recoveryWindow, 10, cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(2));

        // Act
        var expired = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);
        var purged = await host.Sets.PurgeAsync(recoveryWindow, 10, cancellationToken);
        var unsent = await host.Feeds.RecoverAsync(host.Actor, "account", false, pending, cancellationToken);
        var received = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Null(expired);
        Assert.Equal(1, purged);
        Assert.NotNull(unsent);
        Assert.Equal(outgoing, received);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("remove")]
    public async Task SendNext_FeedMembershipTransitionOfAnActiveUser_DeliversItWithoutAResourceWrite(
        string action
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var type = ScimIdentityResourceTypes.User;
        var created = await ArrangeMemberAsync(host, cancellationToken);
        var subject = "/Users/" + ResourceId(created.Resource);
        var grant = await host.GrantAsync("account", ScimSetFeedOperation.Process, cancellationToken);
        if (action == "remove")
        {
            await PublishMembershipAsync(host, subject, "add", cancellationToken);
            Arranged(await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken), "add was sent");
        }

        var jti = await PublishMembershipAsync(host, subject, action, cancellationToken);

        // Act
        var sent = await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken);
        var received = await host.Feeds.RecoverAsync(host.Actor, "account", true, jti, cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(
            received ?? string.Empty,
            grant.Feed.Issuer,
            grant.Feed.Audience,
            grant.VerificationKey);

        var elsewhere = await host.Feeds.RecoverAsync(host.Actor, "distinct", true, jti, cancellationToken);
        await using var read = host.Services.CreateAsyncScope();
        var current = await read
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(s_source, type, ResourceId(created.Resource), cancellationToken);

        var journal = await read
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.True(sent);
        Assert.IsType<string>(received);
        Assert.Equal(subject, SubjectUri(claims));
        var transition = Assert.Single(
            claims
                .GetProperty("events")
                .EnumerateObject());

        Assert.Equal("urn:ietf:params:scim:event:feed:" + action, transition.Name);
        Assert.Empty(transition.Value.EnumerateObject());
        Assert.Null(elsewhere);
        Assert.NotNull(current);
        Assert.Equal(created.Revision, current.Revision);
        Assert.True(
            current
                .Resource
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(1, journal);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("remove")]
    public async Task Collect_FeedMembershipTransitionOfAnActiveUser_DeliversItWithoutAResourceWrite(
        string action
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var type = ScimIdentityResourceTypes.User;
        var created = await ArrangeMemberAsync(host, cancellationToken);
        var subject = "/Users/" + ResourceId(created.Resource);
        var grant = await host.GrantAsync("account", ScimSetFeedOperation.Process, cancellationToken);
        if (action == "remove")
        {
            await PublishMembershipAsync(host, subject, "add", cancellationToken);
            Arranged(
                await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken) == 1,
                "add was collected");
        }

        var jti = await PublishMembershipAsync(host, subject, action, cancellationToken);

        // Act
        var collected = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);
        var received = await host.Feeds.RecoverAsync(host.Actor, "account", true, jti, cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(
            received ?? string.Empty,
            grant.Feed.Issuer,
            grant.Feed.Audience,
            grant.VerificationKey);

        var elsewhere = await host.Feeds.RecoverAsync(host.Actor, "distinct", true, jti, cancellationToken);
        await using var read = host.Services.CreateAsyncScope();
        var current = await read
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .GetAsync(s_source, type, ResourceId(created.Resource), cancellationToken);

        var journal = await read
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, collected);
        Assert.IsType<string>(received);
        Assert.Equal(subject, SubjectUri(claims));
        var transition = Assert.Single(
            claims
                .GetProperty("events")
                .EnumerateObject());

        Assert.Equal("urn:ietf:params:scim:event:feed:" + action, transition.Name);
        Assert.Empty(transition.Value.EnumerateObject());
        Assert.Null(elsewhere);
        Assert.NotNull(current);
        Assert.Equal(created.Revision, current.Revision);
        Assert.True(
            current
                .Resource
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(1, journal);
    }

    private static async Task<string> ArrangeDeliveredAsync(
        SetHost host,
        bool push,
        string id,
        CancellationToken cancellationToken
    )
    {
        if (push)
        {
            Arranged(await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken), "event sent");
            Arranged(!await host.Transport.SendNextAsync(host.Actor, "account", cancellationToken), "nothing left");
        }
        else
        {
            Arranged(
                await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken) == 1,
                "event collected");

            Arranged(
                await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken) == 0,
                "nothing left");
        }

        return await host.OriginalAsync("account", id, cancellationToken);
    }

    private static Task<ScimResourceSnapshot> ArrangeMemberAsync(
        SetHost host,
        CancellationToken cancellationToken
    ) => host.Resources.CreateAsync(
        s_source,
        ScimIdentityResourceTypes.User,
        UserInput(
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member","active":true}
            """),
        cancellationToken);

    private static Task<string> PublishMembershipAsync(
        SetHost host,
        string subject,
        string action,
        CancellationToken cancellationToken
    ) => host.Feeds.PublishAsync(
        host.Actor,
        "account",
        action,
        subject,
        ScimSecurityEvents.Transition("urn:ietf:params:scim:event:feed:" + action),
        host.Clock.GetUtcNow(),
        cancellationToken);
}
