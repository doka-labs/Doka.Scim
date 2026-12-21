using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private static readonly ScimPushPolicy s_physicalPolicy = new("install", "physical", "one");

    [Fact]
    public async Task Begin_UserCreatedBeforeItsGroups_OffersTheUserCreationFirst()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var order = await ArrangeMembershipOrderAsync(host, 0, cancellationToken);

        // Act
        var userEvent = await host.Pushes.BeginAsync(order.Feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            "/Users/" + order.UserId,
            Assert.IsType<ScimPushAttempt>(userEvent)
                .Item.SubjectUri);
    }

    [Fact]
    public async Task Begin_UserCreationWaitingForItsRetry_OffersTheUnrelatedGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var order = await ArrangeMembershipOrderAsync(host, 1, cancellationToken);

        // Act
        var next = await host.Pushes.BeginAsync(order.Feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            "/Groups/" + order.Unrelated,
            Assert.IsType<ScimPushAttempt>(next)
                .Item.SubjectUri);
    }

    [Fact]
    public async Task Begin_UnrelatedGroupConfirmedWhileTheUserCreationWaits_ReturnsNoAttempt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var order = await ArrangeMembershipOrderAsync(host, 2, cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(order.Feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Null(attempt);
    }

    [Fact]
    public async Task Begin_RestartedPublisherAfterTheRetryTime_RetriesOnlyTheUserCreation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var order = await ArrangeMembershipOrderAsync(host, 3, cancellationToken);
        await using var other = host.SecondPublisher();
        await using var restarted = other.CreateAsyncScope();
        var recovered = restarted.ServiceProvider.GetRequiredService<IScimPushStore>();

        // Act
        var retry = await recovered.BeginAsync(order.Feed, s_receiverPolicy, cancellationToken);
        var held = await recovered.BeginAsync(order.Feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            order.UserEvent,
            Assert.IsType<ScimPushAttempt>(retry)
                .Item.Id);

        Assert.Null(held);
    }

    [Fact]
    public async Task Begin_UserCreationConfirmedOnItsRetry_OffersTheDependentGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var order = await ArrangeMembershipOrderAsync(host, 3, cancellationToken);
        await using var other = host.SecondPublisher();
        await using var restarted = other.CreateAsyncScope();
        var recovered = restarted.ServiceProvider.GetRequiredService<IScimPushStore>();
        await ConfirmNextAsync(recovered, order.Feed, s_receiverPolicy, cancellationToken);

        // Act
        var groupEvent = await recovered.BeginAsync(order.Feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            "/Groups/" + order.Dependent,
            Assert.IsType<ScimPushAttempt>(groupEvent)
                .Item.SubjectUri);
    }

    [Fact]
    public async Task End_FirstOfTwoEventsForOneSubject_ReturnsTrueAndKeepsTheLaterEventHeld()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (first, _, feed, policy) = await ArrangeSameSubjectEventsAsync(host, cancellationToken);

        // Act
        var ended = await host
            .Scoped<IScimSetTerminationStore>()
            .EndAsync(feed, new ScimSetTermination(first, "contract", "verified", "reconcile"), cancellationToken);

        var attempt = await host.Pushes.BeginAsync(feed, policy, cancellationToken);

        // Assert
        Assert.True(ended);
        Assert.Null(attempt);
    }

    [Fact]
    public async Task ApplyOrderProof_ReconciledTerminalGap_ReleasesTheLaterEventWithoutAcknowledgingTheLostEvent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (first, second, feed, policy) = await ArrangeSameSubjectEventsAsync(host, cancellationToken);
        Arranged(
            await host
                .Scoped<IScimSetTerminationStore>()
                .EndAsync(feed, new ScimSetTermination(first, "contract", "verified", "reconcile"), cancellationToken),
            "the first event was ended");

        Arranged(await host.Pushes.BeginAsync(feed, policy, cancellationToken) is null, "the later event is held");

        // Act
        var applied = await host.Pushes.ApplyOrderProofAsync(
            feed,
            first,
            (_, _, _) => Task.FromResult<ScimPushOrderEvidence?>(
                new ScimPushOrderEvidence
                {
                    EvidenceId = Guid.NewGuid(),
                    ReconciledTerminalGap = true,
                }),
            cancellationToken);

        var next = await host.Pushes.BeginAsync(feed, policy, cancellationToken);
        var lost = await host.Pushes.InspectAsync(feed, first, cancellationToken);

        // Assert
        Assert.True(applied);
        Assert.Equal(
            second,
            Assert.IsType<ScimPushAttempt>(next, exactMatch: false)
                .Item.Id);

        Assert.Null(
            Assert.IsType<ScimPushState>(lost, exactMatch: false)
                .Acknowledged);
    }

    [Theory]
    [InlineData("/Groups")]
    [InlineData("/Directory/Teams")]
    public async Task Begin_UnqualifiedGroupMembershipNoticeBesideAnIndependentChange_OffersOnlyTheIndependentChange(
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (group, independent, feed) = await ArrangeGroupNoticesAsync(host, endpoint, cancellationToken);

        // Act
        var available = await host.Pushes.BeginAsync(feed, s_physicalPolicy, cancellationToken);
        var state = await host.Pushes.InspectAsync(feed, group, cancellationToken);

        // Assert
        Assert.Equal(
            independent,
            Assert.IsType<ScimPushAttempt>(available)
                .Item.Id);

        Assert.True(
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .WaitingForPrerequisite);
    }

    [Theory]
    [InlineData("/Groups")]
    [InlineData("/Directory/Teams")]
    public async Task Begin_GroupMembershipNoticeQualifiedByExplicitPrerequisites_OffersTheNotice(
        string endpoint
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, _, feed) = await ArrangeGroupNoticesAsync(host, endpoint, cancellationToken);
        Arranged(await host.Pushes.BeginAsync(feed, s_physicalPolicy, cancellationToken));
        host.Authority.Prerequisites = _ => new ScimPushPrerequisites();
        var qualified = await PublishGroupNoticeAsync(host, endpoint + "/3", "members", cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(feed, s_physicalPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            qualified,
            Assert.IsType<ScimPushAttempt>(attempt, exactMatch: false)
                .Item.Id);
    }

    private static async Task ConfirmNextAsync(
        IScimPushStore store,
        ScimSetFeed feed,
        ScimPushPolicy policy,
        CancellationToken cancellationToken
    )
    {
        var attempt = Arranged(await store.BeginAsync(feed, policy, cancellationToken));
        await store.FinishAsync(feed, policy, attempt, ScimPushResult.Confirmed, null, cancellationToken);
    }

    private static async Task<MembershipOrder> ArrangeMembershipOrderAsync(
        SetHost host,
        int steps,
        CancellationToken cancellationToken
    )
    {
        var userType = ScimIdentityResourceTypes.User;
        var groupType = ScimIdentityResourceTypes.Group;
        var user = await host.Resources.CreateAsync(
            s_source,
            userType,
            UserInput(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}
                """),
            cancellationToken);

        var userId = ResourceId(user.Resource);

        async Task<string> MakeGroupAsync(
            string name,
            bool member
        )
        {
            var members = member
                ? new[]
                {
                    new
                    {
                        value = userId,
                        type = "User",
                    },
                }
                : [];

            var input = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { groupType.BaseSchema.Id },
                    displayName = name,
                    members,
                });

            var value = await host.Resources.CreateAsync(
                s_source,
                groupType,
                ScimResourceInputValidator.Parse(input, groupType),
                cancellationToken);

            return ResourceId(value.Resource);
        }

        var order = new MembershipOrder
        {
            UserId = userId,
            Dependent = await MakeGroupAsync("with-user", true),
            Unrelated = await MakeGroupAsync("without-user", false),
            Feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Transmit, cancellationToken)).Feed,
        };

        if (steps < 1)
        {
            return order;
        }

        var userEvent = Arranged(await host.Pushes.BeginAsync(order.Feed, s_receiverPolicy, cancellationToken));
        order.UserEvent = userEvent.Item.Id;
        await host.Pushes.FinishAsync(
            order.Feed,
            s_receiverPolicy,
            userEvent,
            ScimPushResult.Transient,
            host
                .Clock
                .GetUtcNow()
                .AddHours(1),
            cancellationToken);

        if (steps < 2)
        {
            return order;
        }

        await ConfirmNextAsync(host.Pushes, order.Feed, s_receiverPolicy, cancellationToken);
        if (steps < 3)
        {
            return order;
        }

        Arranged(
            await host.Pushes.BeginAsync(order.Feed, s_receiverPolicy, cancellationToken) is null,
            "nothing is offered while the user creation waits");

        host.Clock.Advance(TimeSpan.FromHours(2));

        return order;
    }

    private static async Task<(string First, string Second, ScimSetFeed Feed, ScimPushPolicy Policy)>
        ArrangeSameSubjectEventsAsync(
            SetHost host,
            CancellationToken cancellationToken
        )
    {
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var policy = new ScimPushPolicy("default", feed.ReceiverId, "default-v1");
        var first = await host.PublishAsync("account", "one", "/Users/1", cancellationToken);
        var second = await host.Feeds.PublishAsync(
            host.Actor,
            "account",
            "two",
            "/Users/1",
            ScimSecurityEvents.Transition(ScimEventUris.FeedRemove),
            host.Clock.GetUtcNow(),
            cancellationToken);

        return (first, second, feed, policy);
    }

    private static Task<string> PublishGroupNoticeAsync(
        SetHost host,
        string subject,
        string attribute,
        CancellationToken cancellationToken
    ) => host.Feeds.PublishAsync(
        host.Actor,
        "account",
        "action",
        subject,
        ScimSecurityEvents.Provisioning("PATCH", [attribute], null),
        host.Clock.GetUtcNow(),
        cancellationToken);

    private static async Task<(string Group, string Independent, ScimSetFeed Feed)> ArrangeGroupNoticesAsync(
        SetHost host,
        string endpoint,
        CancellationToken cancellationToken
    )
    {
        host.Authority.SubjectTypes = [new ScimResourceTypeDefinition("Group", endpoint, ScimIdentitySchemas.Group)];
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var group = await PublishGroupNoticeAsync(host, endpoint + "/1", "members", cancellationToken);
        var independent = await PublishGroupNoticeAsync(host, endpoint + "/2", "displayName", cancellationToken);

        return (group, independent, feed);
    }

    private sealed class MembershipOrder
    {
        internal required string UserId { get; init; }
        internal required string Dependent { get; init; }
        internal required string Unrelated { get; init; }
        internal required ScimSetFeed Feed { get; init; }
        internal string UserEvent { get; set; } = string.Empty;
    }
}
