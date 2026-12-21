namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A feed whose channel reads only some type values of a multi-valued attribute sees no element of another type:
///     a change of such an element alone sends no event, and a payload omits those elements.
/// </summary>
public abstract partial class ScimChannelFeedSpecification<TServer>
{
    private const string AliceWithTwoEmails = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice",
        "emails":[{"value":"alice@work.example","type":"work"},{"value":"alice@home.example","type":"home"}]}
        """;

    private const string HomeEmailPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"emails[type eq \"home\"].value","value":"alice@new.example"}]}
        """;

    private const string TitleAndHomeEmailPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"title","value":"Manager"},
        {"op":"replace","path":"emails[type eq \"home\"].value","value":"alice@new.example"}]}
        """;

    private const string WorkEmailPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"emails[type eq \"work\"].value","value":"alice@new.example"}]}
        """;

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_TitleAndAnUnreadableElementToANoticeFeed_NamesOnlyTheTitle(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.OfferWorkFeed();
        var id = await lab.CreateAsync(AliceWithTwoEmails);
        lab.RequireNotices();

        // Act
        await lab.PatchAsync(id, TitleAndHomeEmailPatch);

        // Assert
        var attributes = (await lab.EventsAsync(FeedLab.WorkFeed))[1]
            .GetProperty("events")
            .GetProperty("urn:ietf:params:scim:event:prov:patch:notice")
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(attribute => attribute.GetString())
            .ToArray();

        Assert.Equal(["title"], attributes);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ReadableElementToAStrictFullFeed_CommitsAndSendsTheVisibleList(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.OfferWorkFeed();
        var id = await lab.CreateAsync(AliceWithTwoEmails);
        lab.RequireFullEvents();

        // Act
        var error = await Record.ExceptionAsync(() => lab.PatchAsync(id, WorkEmailPatch));

        // Assert
        Assert.Null(error);
        var operation = Assert.Single(
            (await lab.EventsAsync(FeedLab.WorkFeed))[1]
            .GetProperty("events")
            .GetProperty("urn:ietf:params:scim:event:prov:patch:full")
            .GetProperty("data")
            .GetProperty("Operations")
            .EnumerateArray());

        Assert.Equal(
            ("replace", "emails", "alice@new.example"),
            (operation
                .GetProperty("op")
                .GetString(), operation
                .GetProperty("path")
                .GetString(), Assert
                .Single(
                    operation
                        .GetProperty("value")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EmailsOfTwoTypes_SendsOnlyTheReadableTypeToTheFeed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.OfferWorkFeed();

        // Act
        await lab.CreateAsync(AliceWithTwoEmails);

        // Assert
        var emails = Data(Assert.Single(await lab.EventsAsync(FeedLab.WorkFeed)))
            .GetProperty("emails")
            .EnumerateArray()
            .Select(email => email
                .GetProperty("value")
                .GetString())
            .ToArray();

        Assert.Equal(["alice@work.example"], emails);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_OnlyAnElementOfAnUnreadableType_SendsNoEventToTheFeed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.OfferWorkFeed();
        var id = await lab.CreateAsync(AliceWithTwoEmails);

        // Act
        await lab.PatchAsync(id, HomeEmailPatch);

        // Assert
        Assert.Single(await lab.EventsAsync(FeedLab.WorkFeed));
        Assert.Equal(2, (await lab.EventsAsync(FeedLab.AllFeed)).Count);
    }
}
