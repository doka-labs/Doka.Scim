using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task Begin_CreateNoticeAtAnUnregisteredCollectionBeforeAGroup_OffersTheNotice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (aliasNotice, _, feed) = await ArrangeAliasNoticeAndGroupAsync(host, cancellationToken);

        // Act
        var first = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            aliasNotice,
            Assert.IsType<ScimPushAttempt>(first)
                .Item.Id);
    }

    [Fact]
    public async Task Begin_OnlyTheCreateNoticeAtAnUnregisteredCollectionConfirmed_KeepsTheGroupHeld()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, _, feed) = await ArrangeAliasNoticeAndGroupAsync(host, cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Null(attempt);
    }

    [Fact]
    public async Task Begin_CreateNoticeForTheMemberPublishedLater_OffersThatNotice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, _, feed) = await ArrangeAliasNoticeAndGroupAsync(host, cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);
        Arranged(
            await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken) is null,
            "the group waits for its member");

        var user = await PublishUserNoticeAsync(host, "user-notice", "/Users/foo", cancellationToken);

        // Act
        var actual = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            user,
            Assert.IsType<ScimPushAttempt>(actual)
                .Item.Id);
    }

    [Fact]
    public async Task Begin_CreateNoticeForTheMemberConfirmed_OffersTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, group, feed) = await ArrangeAliasNoticeAndGroupAsync(host, cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);
        Arranged(
            await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken) is null,
            "the group waits for its member");

        await PublishUserNoticeAsync(host, "user-notice", "/Users/foo", cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);

        // Act
        var eligible = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(
            group,
            Assert.IsType<ScimPushAttempt>(eligible)
                .Item.Id);
    }

    [Theory]
    [InlineData(false, "/v2/Teams/group-1")]
    [InlineData(true, "/v2/Teams/group-1")]
    [InlineData(false, "/v2/T%65ams/group-1")]
    [InlineData(true, "/v2/T%65ams/group-1")]
    public async Task Begin_VersionedGroupMembershipChangeBesideAnotherRegisteredSchema_OffersOnlyTheOtherSchema(
        bool full,
        string subject
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, free, feed) = await ArrangeVersionedMembershipAsync(host, full, subject, cancellationToken);

        // Act
        var ready = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);

        // Assert
        Assert.Equal(host.Authority.SubjectServiceBase, feed.Scope.ServiceBase);
        Assert.Equal(
            free,
            Assert.IsType<ScimPushAttempt>(ready)
                .Item.Id);
    }

    [Theory]
    [InlineData(false, "/v2/Teams/group-1")]
    [InlineData(true, "/v2/Teams/group-1")]
    [InlineData(false, "/v2/T%65ams/group-1")]
    [InlineData(true, "/v2/T%65ams/group-1")]
    public async Task Begin_OtherRegisteredSchemaConfirmed_KeepsTheVersionedGroupMembershipChangeWaiting(
        bool full,
        string subject
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (held, _, feed) = await ArrangeVersionedMembershipAsync(host, full, subject, cancellationToken);
        await ConfirmNextAsync(host, feed, s_receiverPolicy, cancellationToken);

        // Act
        var attempt = await host.Pushes.BeginAsync(feed, s_receiverPolicy, cancellationToken);
        var state = await host.Pushes.InspectAsync(feed, held, cancellationToken);

        // Assert
        Assert.Null(attempt);
        Assert.True(
            Assert.IsType<ScimPushState>(state, exactMatch: false)
                .WaitingForPrerequisite);
    }

    private static async Task<(string AliasNotice, string Group, ScimSetFeed Feed)> ArrangeAliasNoticeAndGroupAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;
        var aliasNotice = await PublishUserNoticeAsync(host, "alias-notice", "/Aliases/foo", cancellationToken);
        var group = await host.Feeds.PublishAsync(
            host.Actor,
            "combined",
            "create-group",
            "/Groups/team",
            GroupFull("POST", "team", "foo"),
            host.Clock.GetUtcNow(),
            cancellationToken);

        return (aliasNotice, group, feed);
    }

    private static async Task<(string Held, string Free, ScimSetFeed Feed)> ArrangeVersionedMembershipAsync(
        SetHost host,
        bool full,
        string subject,
        CancellationToken cancellationToken
    )
    {
        host.Authority.SubjectServiceBase = new Uri("https://sender.example/scim/v2/");
        var other = new ScimSchemaDefinition(
            "urn:example:documents",
            "Folder",
            [new ScimAttributeDefinition("members", ScimAttributeType.Text, multiValued: true)]);

        host.Authority.SubjectTypes =
        [
            new ScimResourceTypeDefinition("Group", "/Teams", ScimIdentitySchemas.Group),
            new ScimResourceTypeDefinition("Folder", "/Teams/Groups", other),
        ];

        var feed = (await host.GrantAsync("combined", ScimSetFeedOperation.Transmit, cancellationToken)).Feed;

        JsonObject Change(
            bool group
        ) => full
            ? ScimSecurityEvents.Provisioning(
                "PATCH",
                null,
                new JsonObject
                {
                    ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:PatchOp"),
                    ["Operations"] = new JsonArray(
                        new JsonObject
                        {
                            ["op"] = "add",
                            ["path"] = "members",
                            ["value"] = group
                                ? new JsonArray(
                                    new JsonObject
                                    {
                                        ["type"] = "User",
                                        ["value"] = "person",
                                    })
                                : new JsonArray("person"),
                        }),
                })
            : ScimSecurityEvents.Provisioning("PATCH", ["members"], null);

        var held = await host.Feeds.PublishAsync(
            host.Actor,
            "combined",
            "update-team",
            subject,
            Change(true),
            host.Clock.GetUtcNow(),
            cancellationToken);

        var free = await host.Feeds.PublishAsync(
            host.Actor,
            "combined",
            "update-folder",
            "/v2/Teams/Groups/folder-1",
            Change(false),
            host.Clock.GetUtcNow(),
            cancellationToken);

        return (held, free, feed);
    }
}
