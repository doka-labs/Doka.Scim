using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A SET feed serves one configured channel: it receives a change only when the channel may read a changed field,
///     and the event shows only fields the channel may read, with the channel's modification time.
/// </summary>
public abstract partial class ScimChannelFeedSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Alice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","title":"Engineer"}
        """;

    private const string TitlePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"title","value":"Manager"}]}
        """;

    private const string NickNamePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"nickName","value":"Al"}]}
        """;

    private const string TitleAndNickNamePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"title","value":"Manager"},
        {"op":"replace","path":"nickName","value":"Al"}]}
        """;

    private const string ActivationAndNickNamePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"add","path":"active","value":true},
        {"op":"replace","path":"nickName","value":"Al"}]}
        """;

    protected ScimChannelFeedSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FieldTheFeedChannelCannotRead_PublishesNoEventToThatFeed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);

        // Act
        await lab.PatchAsync(id, TitlePatch);

        // Assert
        Assert.Equal(1, await lab.PublicationsAsync(FeedLab.NarrowFeed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FieldTheFeedChannelCannotRead_PublishesTheEventToAFeedWhoseChannelReadsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);

        // Act
        await lab.PatchAsync(id, TitlePatch);

        // Assert
        Assert.Equal(2, await lab.PublicationsAsync(FeedLab.AllFeed));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FieldTheFeedChannelReadsAfterAHiddenChange_CarriesTheModificationTimeOfTheChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        await lab.PatchAsync(id, TitlePatch);

        // Act
        await lab.PatchAsync(id, NickNamePatch);

        // Assert
        var events = await lab.EventsAsync(FeedLab.NarrowFeed);
        var view = await lab.GetAsync(lab.Narrow, id);
        Assert.Equal(2, events.Count);
        var modified = DateTimeOffset.Parse(
            ScimChannelHarness.Meta(view, "lastModified"),
            CultureInfo.InvariantCulture);

        Assert.Equal(
            (modified.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / (decimal)TimeSpan.TicksPerSecond,
            events[1]
                .GetProperty("toe")
                .GetDecimal());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FeedChannelReadsTheUser_CarriesTheModificationTimeOfTheChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);

        // Act
        var id = await lab.CreateAsync(Alice);

        // Assert
        var view = await lab.GetAsync(lab.Narrow, id);
        Assert.Equal(
            ScimChannelHarness.Meta(view, "lastModified"),
            Data(Assert.Single(await lab.EventsAsync(FeedLab.NarrowFeed)))
                .GetProperty("meta")
                .GetProperty("lastModified")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FieldTheFeedChannelCannotRead_LeavesTheFieldOutOfTheEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);

        // Act
        await lab.CreateAsync(Alice);

        // Assert
        var data = Data(Assert.Single(await lab.EventsAsync(FeedLab.NarrowFeed)));
        Assert.False(data.TryGetProperty("title", out _));
        Assert.Equal(
            "alice",
            data
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FieldTheFeedChannelReads_KeepsTheFieldInTheEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);

        // Act
        await lab.CreateAsync(Alice);

        // Assert
        Assert.Equal(
            "Engineer",
            Data(Assert.Single(await lab.EventsAsync(FeedLab.AllFeed)))
                .GetProperty("title")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_VisibleAndHiddenField_NamesNoHiddenFieldInTheEventOfThatFeed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);

        // Act
        await lab.PatchAsync(id, TitleAndNickNamePatch);

        // Assert
        var events = (await lab.EventsAsync(FeedLab.NarrowFeed))[1]
            .GetProperty("events")
            .GetRawText();

        Assert.Contains("nickName", events, StringComparison.Ordinal);
        Assert.DoesNotContain("title", events, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_FeedNoChannelServes_RefusesTheWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.OfferUnboundFeed();

        // Act
        var failure = await Record.ExceptionAsync(() => lab.CreateAsync(Alice));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ActivationTheFeedChannelCannotRead_PublishesNoLifecycleEventToThatFeed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.CoupleActivation();

        // Act
        await lab.PatchAsync(id, ActivationAndNickNamePatch);

        // Assert
        Assert.DoesNotContain(
            await lab.EventsAsync(FeedLab.NarrowFeed),
            claims => claims
                .GetProperty("events")
                .TryGetProperty(ScimEventUris.Activate, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ActivationTheFeedChannelReads_PublishesTheLifecycleEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.CoupleActivation();

        // Act
        await lab.PatchAsync(id, ActivationAndNickNamePatch);

        // Assert
        Assert.Contains(
            await lab.EventsAsync(FeedLab.AllFeed),
            claims => claims
                .GetProperty("events")
                .TryGetProperty(ScimEventUris.Activate, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_VisibleAndHiddenFieldToANoticeFeed_NamesOnlyTheVisibleField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.RequireNotices();

        // Act
        await lab.PatchAsync(id, TitleAndNickNamePatch);

        // Assert
        var attributes = (await lab.EventsAsync(FeedLab.NarrowFeed))[1]
            .GetProperty("events")
            .GetProperty("urn:ietf:params:scim:event:prov:patch:notice")
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(attribute => attribute.GetString())
            .ToArray();

        Assert.Equal(["nickName"], attributes);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_VisibleAndHiddenFieldToAStrictFullFeed_CommitsTheWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.RequireFullEvents();

        // Act
        var failure = await Record.ExceptionAsync(() => lab.PatchAsync(id, TitleAndNickNamePatch));

        // Assert
        Assert.Null(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_VisibleAndHiddenFieldToAStrictFullFeed_SendsAFullEventOfTheVisibleField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.RequireFullEvents();

        // Act
        await lab.PatchAsync(id, TitleAndNickNamePatch);

        // Assert
        var events = (await lab.EventsAsync(FeedLab.NarrowFeed))[1]
            .GetProperty("events");

        var full = events
            .GetProperty("urn:ietf:params:scim:event:prov:patch:full")
            .GetRawText();

        Assert.Contains("nickName", full, StringComparison.Ordinal);
        Assert.DoesNotContain("title", events.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ConfirmedActivationTheFeedChannelCannotRead_PublishesNoLifecycleEventToThatFeed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.ConfirmActivation();

        // Act
        await lab.PatchAsync(id, NickNamePatch);

        // Assert
        Assert.DoesNotContain(
            await lab.EventsAsync(FeedLab.NarrowFeed),
            claims => claims
                .GetProperty("events")
                .TryGetProperty(ScimEventUris.Activate, out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ConfirmedActivationTheFeedChannelReads_PublishesTheLifecycleEvent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.ConfirmActivation();

        // Act
        await lab.PatchAsync(id, NickNamePatch);

        // Assert
        Assert.Contains(
            await lab.EventsAsync(FeedLab.AllFeed),
            claims => claims
                .GetProperty("events")
                .TryGetProperty(ScimEventUris.Activate, out _));
    }

    /// <summary>Gets the resource of the creation event that a SET carries.</summary>
    private static JsonElement Data(
        JsonElement claims
    ) => claims
        .GetProperty("events")
        .GetProperty("urn:ietf:params:scim:event:prov:create:full")
        .GetProperty("data");
}
