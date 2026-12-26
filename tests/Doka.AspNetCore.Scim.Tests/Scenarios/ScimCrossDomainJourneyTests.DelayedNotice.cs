using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimCrossDomainJourneyTests
{
    [Fact]
    public async Task ReadAsync_FirstReadOfATransferableUser_ReturnsTheDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.Created, cancellationToken);

        // Act
        var name = await journey.Badge.ReadAsync(NoticeJourney.Now, cancellationToken);

        // Assert
        Assert.Equal("First", name);
    }

    [Fact]
    public async Task GetUser_RegionAWhileNoticesAreNotPermitted_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BadgePrimed, cancellationToken);

        // Act
        using var allowed = await journey.Peer.GetAsync("region-a", journey.Resource, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task Poll_UserReadWhileNoticesAreNotPermitted_Returns200WithoutASet()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BadgePrimed, cancellationToken);
        using var allowed = await journey.Peer.GetAsync("region-a", journey.Resource, cancellationToken);

        // Act
        using var poll = await PollAsync(journey.Peer, "region-a", cancellationToken);
        var body = await BodyAsync(poll, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        Assert.Empty(
            Assert
                .IsType<JsonNode>(body["sets"], exactMatch: false)
                .AsObject());
    }

    [Fact]
    public async Task GetUser_RegionWithoutTransferGrant_Returns404WithoutIdentifierOrPrivateData()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BadgePrimed, cancellationToken);

        // Act
        using var denied = await journey.Peer.GetAsync("region-b", journey.Resource, cancellationToken);
        var diagnostic = (await BodyAsync(denied, cancellationToken)).ToJsonString();

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.DoesNotContain(journey.Id, diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("Private", diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Poll_RegionWithoutFeedGrant_Returns404WithoutNamingTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BadgePrimed, cancellationToken);

        // Act
        using var deniedFeed = await PollAsync(journey.Peer, "region-b", cancellationToken);
        var diagnostic = (await BodyAsync(deniedFeed, cancellationToken)).ToJsonString();

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, deniedFeed.StatusCode);
        Assert.DoesNotContain(journey.Id, diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("Private", diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Poll_NameChangedWhileOnlyNoticesArePermitted_ReturnsOneNoticeNamingTheAttributeWithoutData()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.Published, cancellationToken);

        // Act
        using var notification = await PollAsync(journey.Peer, "region-a", cancellationToken);
        var body = await BodyAsync(notification, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, notification.StatusCode);
        var original = Assert.Single(
            Assert
                .IsType<JsonNode>(body["sets"], exactMatch: false)
                .AsObject());

        var claims = ScimSetCodec.Verify(
            Assert
                .IsType<JsonNode>(original.Value, exactMatch: false)
                .GetValue<string>(),
            "publisher",
            "region-a",
            journey.Peer.VerificationKey);

        Assert.Equal(
            original.Key,
            claims
                .GetProperty("jti")
                .GetString());

        Assert.Equal(
            "/" + journey.Resource,
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString());

        var notice = Assert.Single(
            claims
                .GetProperty("events")
                .EnumerateObject());

        Assert.Equal("urn:ietf:params:scim:event:prov:patch:notice", notice.Name);
        Assert.Equal(
            "displayName",
            Assert
                .Single(
                    notice
                        .Value
                        .GetProperty("attributes")
                        .EnumerateArray())
                .GetString());

        Assert.False(notice.Value.TryGetProperty("data", out _));
        Assert.DoesNotContain("Published", claims.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_InvalidatedWhileTransferIsNotPermitted_ReturnsNull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.NoticeReceived, cancellationToken);
        journey.Badge.Invalidate();

        // Act
        var name = await journey.Badge.ReadAsync(NoticeJourney.Now.AddSeconds(1), cancellationToken);

        // Assert
        Assert.Null(name);
    }

    [Fact]
    public async Task GetUser_RegionAFollowsTheNoticeWhileTransferIsNotPermitted_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BadgeInvalidated, cancellationToken);

        // Act
        using var refused = await journey.Peer.GetAsync("region-a", journey.Subject, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
    }

    [Fact]
    public async Task Poll_RegionAAcknowledgesTheNotice_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BadgeInvalidated, cancellationToken);

        // Act
        using var ack = await journey.AcknowledgeAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, ack.StatusCode);
    }

    [Fact]
    public async Task ReadAsync_NoticeAcknowledgedWhileTransferIsNotPermitted_ReturnsNullAndKeepsTheStoredName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.Acknowledged, cancellationToken);

        // Act
        var name = await journey.Badge.ReadAsync(NoticeJourney.Now.AddSeconds(2), cancellationToken);

        // Assert
        Assert.Null(name);
        Assert.Equal("First", journey.Badge.StoredDisplayName);
    }

    [Fact]
    public async Task Poll_NameChangedAfterNoticesWereWithdrawn_Returns200WithoutASet()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.RenamedSilently, cancellationToken);

        // Act
        using var poll = await PollAsync(journey.Peer, "region-a", cancellationToken);
        var body = await BodyAsync(poll, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        Assert.Empty(
            Assert
                .IsType<JsonNode>(body["sets"], exactMatch: false)
                .AsObject());
    }

    [Fact]
    public async Task ReadAsync_TransferPermittedAgainAfterInvalidation_ReturnsTheCurrentName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.TransferRestored, cancellationToken);

        // Act
        var name = await journey.Badge.ReadAsync(NoticeJourney.RefreshedAt, cancellationToken);

        // Assert
        Assert.Equal("After notification", name);
    }

    [Fact]
    public async Task ReadAsync_TransferWithdrawnOneTickBeforeTheMaximumAge_ReturnsTheStoredName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.TransferWithdrawn, cancellationToken);

        // Act
        var name = await journey.Badge.ReadAsync(NoticeJourney.LastValidInstant, cancellationToken);

        // Assert
        Assert.Equal("After notification", name);
    }

    [Fact]
    public async Task ReadAsync_TransferWithdrawnAtTheMaximumAge_ReturnsNull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.StoredNameServed, cancellationToken);

        // Act
        var name = await journey.Badge.ReadAsync(NoticeJourney.ExpiresAt, cancellationToken);

        // Assert
        Assert.Null(name);
    }

    [Fact]
    public async Task ReadAsync_TransferPermittedAgainAtTheMaximumAge_ReturnsTheCurrentName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.ExpiredReadRefused, cancellationToken);
        journey.Peer.PermitTransfer = true;

        // Act
        var name = await journey.Badge.ReadAsync(NoticeJourney.ExpiresAt, cancellationToken);

        // Assert
        Assert.Equal("After notification", name);
    }

    [Fact]
    public async Task GetUser_RegionAFollowsTheNoticeAfterTransferIsPermitted_ReturnsTheCurrentAuthorizedFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BadgeRecovered, cancellationToken);

        // Act
        using var late = await journey.Peer.GetAsync("region-a", journey.Subject, cancellationToken);
        var current = await BodyAsync(late, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        Assert.Equal(
            "After notification",
            Assert
                .IsType<JsonNode>(current["displayName"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Ada",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(current["name"], exactMatch: false)["givenName"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.Equal(
            "Engineering",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(current[ScimRegionalPeer.Enterprise], exactMatch: false)["department"],
                    exactMatch: false)
                .GetValue<string>());

        Assert.DoesNotContain("Private", current.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(
            2,
            Assert
                .IsType<JsonNode>(current["emails"], exactMatch: false)
                .AsArray()
                .Count);
    }

    [Fact]
    public async Task GetUser_RegionAReadsAUserOtherThanTheSelectedSubject_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BadgeRecovered, cancellationToken);

        // Act
        using var unrelated = await journey.Peer.GetAsync("region-a", "Users/" + journey.OtherId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, unrelated.StatusCode);
    }

    [Fact]
    public async Task Poll_NameChangedWhileNoticeAndTransferArePermitted_ReturnsOneSet()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BothPermitted, cancellationToken);

        // Act
        using var both = await PollAsync(journey.Peer, "region-a", cancellationToken);
        var body = await BodyAsync(both, cancellationToken);

        // Assert
        Assert.Single(
            Assert
                .IsType<JsonNode>(body["sets"], exactMatch: false)
                .AsObject());
    }

    [Fact]
    public async Task GetUser_RegionAFollowsTheNoticeWhileNoticeAndTransferArePermitted_ReturnsTheCurrentName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await NoticeJourney.ArrangeAsync(NoticeStage.BothPermitted, cancellationToken);
        using var both = await PollAsync(journey.Peer, "region-a", cancellationToken);

        // Act
        var authorized = await ReadJsonAsync(journey.Peer, "region-a", journey.Subject, cancellationToken);

        // Assert
        Assert.Equal(
            "Both permitted",
            Assert
                .IsType<JsonNode>(authorized["displayName"], exactMatch: false)
                .GetValue<string>());
    }
}
