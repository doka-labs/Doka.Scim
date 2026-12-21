using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string MiraAlias = "/Users/mira";
    private const string MiraResourceId = "record-1";
    private static readonly ScimPushPolicy s_receiverPolicy = new("install", "receiver", "p1");

    [Fact]
    public async Task Publish_ManualCreateNoticeUnderAnAlias_PublishesTheSelectedResourceId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        var created = await PublishManualCreationAsync(host, true, cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "combined", false, created, cancellationToken);
        var verified = await ClaimsAsync(original, host.Key);

        // Assert
        Assert.IsType<string>(original);
        var subject = verified.GetProperty("sub_id");
        Assert.Equal(MiraAlias, Text(subject, "uri"));
        Assert.Equal(MiraResourceId, Text(subject, "id"));
    }

    [Fact]
    public async Task Publish_ManualFullCreateUnderAnAlias_PublishesNoSubjectId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        var created = await PublishManualCreationAsync(host, false, cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "combined", false, created, cancellationToken);
        var verified = await ClaimsAsync(original, host.Key);

        // Assert
        Assert.IsType<string>(original);
        var subject = verified.GetProperty("sub_id");
        Assert.Equal(MiraAlias, Text(subject, "uri"));
        Assert.False(subject.TryGetProperty("id", out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Begin_GroupsPublishedAfterAManualCreation_OffersTheCreationAndHoldsTheGroups(
        bool notice
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (created, _, feed) = await ArrangeManualCreationWithGroupsAsync(host, notice, cancellationToken);

        // Act
        var first = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);
        var held = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            created,
            Assert.IsType<ScimPushAttempt>(first)
                .Item.Id);

        Assert.Null(held);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Begin_ManualCreationConfirmed_OffersTheGroupNamingTheActualResource(
        bool notice
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, actualGroup, feed) = await ArrangeManualCreationWithGroupsAsync(host, notice, cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);

        // Act
        var groupDelivery = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            actualGroup,
            Assert.IsType<ScimPushAttempt>(groupDelivery)
                .Item.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Begin_GroupNamingTheActualResourceConfirmed_KeepsTheGroupNamingTheAliasHeld(
        bool notice
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, _, feed) = await ArrangeManualCreationWithGroupsAsync(host, notice, cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);

        // Act
        var remaining = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Null(remaining);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Begin_ManualGroupFullUnderAnAliasBeforeItsMemberExists_ReturnsNoAttempt(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        await PublishAliasGroupAsync(host, method, cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Null(attempt);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Begin_MemberCreationPublishedAfterTheWaitingGroup_OffersOnlyTheCreation(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        await PublishAliasGroupAsync(host, method, cancellationToken);
        Arranged(
            await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken) is null,
            "the group waits for its member");

        var notice = await PublishUserNoticeAsync(host, "create-user", "/Users/foo", cancellationToken);

        // Act
        var first = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);
        var held = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            notice,
            Assert.IsType<ScimPushAttempt>(first)
                .Item.Id);

        Assert.Null(held);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Begin_MemberCreationConfirmed_OffersTheWaitingGroup(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var group = await PublishAliasGroupAsync(host, method, cancellationToken);
        Arranged(
            await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken) is null,
            "the group waits for its member");

        await PublishUserNoticeAsync(host, "create-user", "/Users/foo", cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);

        // Act
        var eligible = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            group,
            Assert.IsType<ScimPushAttempt>(eligible)
                .Item.Id);
    }

    private static Task ConfirmNextAsync(
        SetHost host,
        ScimSetFeed feed,
        ScimPushPolicy policy,
        CancellationToken cancellationToken
    ) => ConfirmNextAsync(host.Pushes, feed, policy, cancellationToken);

    private static Task<string> PublishManualCreationAsync(
        SetHost host,
        bool notice,
        CancellationToken cancellationToken
    )
    {
        if (notice)
        {
            host.Authority.CombinedSubjects = new ScimSetEventPolicy
            {
                SelectOutboundIdentifiers = uri => uri == MiraAlias
                    ? new JsonObject { ["id"] = MiraResourceId }
                    : null,
            };
        }

        var creation = notice
            ? ScimSecurityEvents.Provisioning("POST", ["userName"], null)
            : ScimSecurityEvents.Provisioning(
                "POST",
                null,
                new JsonObject
                {
                    ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                    ["id"] = MiraResourceId,
                    ["userName"] = "mira",
                    ["meta"] = new JsonObject
                    {
                        ["resourceType"] = "User",
                        ["location"] = "https://sender.example/scim/v2/Users/record-1",
                    },
                });

        return host.Feeds.PublishAsync(
            host.Actor,
            "combined",
            "create-user",
            MiraAlias,
            creation,
            host.Clock.GetUtcNow(),
            cancellationToken);
    }

    private static async Task<(string Created, string ActualGroup, ScimSetFeed Feed)>
        ArrangeManualCreationWithGroupsAsync(
            SetHost host,
            bool notice,
            CancellationToken cancellationToken
        )
    {
        var created = await PublishManualCreationAsync(host, notice, cancellationToken);
        await PublishGroupAsync(host, "alias-group", "mira", cancellationToken);
        var actualGroup = await PublishGroupAsync(host, "actual-group", MiraResourceId, cancellationToken);
        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;

        return (created, actualGroup, feed);
    }

    private static Task<string> PublishGroupAsync(
        SetHost host,
        string groupId,
        string memberId,
        CancellationToken cancellationToken
    ) => host.Feeds.PublishAsync(
        host.Actor,
        "combined",
        "create-" + groupId,
        "/Groups/" + groupId,
        GroupFull("POST", groupId, memberId),
        host.Clock.GetUtcNow(),
        cancellationToken);

    private static Task<string> PublishAliasGroupAsync(
        SetHost host,
        string method,
        CancellationToken cancellationToken
    ) => host.Feeds.PublishAsync(
        host.Actor,
        "combined",
        "write-group",
        "/Aliases/foo",
        GroupFull(method, "team", "foo"),
        host.Clock.GetUtcNow(),
        cancellationToken);

    private static Task<string> PublishUserNoticeAsync(
        SetHost host,
        string transaction,
        string subject,
        CancellationToken cancellationToken
    ) => host.Feeds.PublishAsync(
        host.Actor,
        "combined",
        transaction,
        subject,
        ScimSecurityEvents.Provisioning("POST", ["userName"], null),
        host.Clock.GetUtcNow(),
        cancellationToken);

    private static JsonObject GroupFull(
        string method,
        string groupId,
        string memberId
    ) => ScimSecurityEvents.Provisioning(
        method,
        null,
        new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
            ["id"] = groupId,
            ["displayName"] = groupId,
            ["members"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "User",
                    ["value"] = memberId,
                }),
            ["meta"] = new JsonObject
            {
                ["resourceType"] = "Group",
                ["location"] = "https://sender.example/scim/v2/Groups/" + groupId,
            },
        });
}
