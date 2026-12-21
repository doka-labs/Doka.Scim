using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A file run writes through the SCIM operations, so its writes raise the SCIM events of the feeds like the
///     writes of a SCIM client.
/// </summary>
public abstract partial class ScimChannelFeedSpecification<TServer>
{
    private const string CreateFull = "urn:ietf:params:scim:event:prov:create:full";
    private const string CreateNotice = "urn:ietf:params:scim:event:prov:create:notice";
    private const string PatchFull = "urn:ietf:params:scim:event:prov:patch:full";

    [Theory]
    [DatabaseLines]
    public async Task RunFileAsync_FileCreatesAUser_PublishesACreateFullEventWithTheUserAndItsId(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);

        // Act
        var report = await lab.RunFileAsync(false, FileRecord("1001", "alice", "Engineer"));

        // Assert
        var id = Assert.Single(report.Results)
            .ResourceId;

        var events = Assert
            .Single(await lab.EventsAsync(FeedLab.AllFeed))
            .GetProperty("events");

        var data = events
            .GetProperty(CreateFull)
            .GetProperty("data");

        Assert.Equal(
            (CreateFull, id, "1001", "alice", "Engineer"),
            (EventUris(events), Text(data, "id"), Text(data, "externalId"), Text(data, "userName"),
                Text(data, "title")));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunFileAsync_FileCreatesAUserForANoticeFeed_NamesItsAttributesAndAUriAReaderCanGet(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.RequireNotices();

        // Act
        var report = await lab.RunFileAsync(false, FileRecord("1001", "alice", "Engineer"));

        // Assert
        var id = Assert.Single(report.Results)
            .ResourceId;

        var claims = Assert.Single(await lab.EventsAsync(FeedLab.AllFeed));
        var notice = claims
            .GetProperty("events")
            .GetProperty(CreateNotice);

        var attributes = notice
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(attribute => attribute.GetString())
            .ToArray();

        Assert.Contains("userName", attributes);
        Assert.Contains("title", attributes);
        Assert.False(notice.TryGetProperty("data", out _));
        Assert.Equal("/Users/" + id, Text(claims.GetProperty("sub_id"), "uri"));
        var read = await lab.GetAsync(lab.Narrow, id ?? string.Empty);
        Assert.Equal(id, ScimChannelHarness.Id(read));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunFileAsync_ExtraFilePatchesAUser_PublishesAPatchFullEventWithItsOperations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        await lab.RunFileAsync(false, FileRecord("1001", "alice", "Engineer"));

        // Act
        await lab.RunFileAsync(true, FileRecord("1001", null, "Manager"));

        // Assert
        var operation = Assert.Single(
            (await lab.EventsAsync(FeedLab.AllFeed))[1]
            .GetProperty("events")
            .GetProperty(PatchFull)
            .GetProperty("data")
            .GetProperty("Operations")
            .EnumerateArray());

        Assert.Equal(
            ("replace", "title", "Manager"),
            (Text(operation, "op"), Text(operation, "path"), Text(operation, "value")));
    }

    private static ScimSourceRow FileRecord(
        string number,
        string? login,
        string title
    ) => new(
        1,
        JsonSerializer.SerializeToElement(
            new
            {
                number,
                login,
                title,
            }));

    private static string EventUris(
        JsonElement events
    ) => string.Join(
        " ",
        events
            .EnumerateObject()
            .Select(item => item.Name));

    private static string? Text(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;
}
