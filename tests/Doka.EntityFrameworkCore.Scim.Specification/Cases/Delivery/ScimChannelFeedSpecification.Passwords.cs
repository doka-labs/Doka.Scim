using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A password never reaches an event, whichever write sets it and whichever form the feed agreed on.</summary>
public abstract partial class ScimChannelFeedSpecification<TServer>
{
    private const string Secret = "Correct-Horse-7";

    private const string AliceWithAPassword = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","title":"Engineer",
        "password":"Correct-Horse-7"}
        """;

    private const string PasswordPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"password","value":"Correct-Horse-7"}]}
        """;

    private const string PasswordAndTitlePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"title","value":"Manager"},
        {"op":"replace","path":"password","value":"Correct-Horse-7"}]}
        """;

    // WHY: The recipient learns the created user, and the event does not mention a value that no SCIM reader may see.
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_UserWithAPassword_PublishesTheFullEventWithoutIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.Publish(ScimPublicationMode.Full);

        // Act
        await lab.CreateAsync(AliceWithAPassword);

        // Assert
        var claims = Assert.Single(await lab.EventsAsync(FeedLab.AllFeed));
        var data = Data(claims);
        Assert.Equal("alice", Text(data, "userName"));
        Assert.False(data.TryGetProperty("password", out _));
        AssertNoSecret(claims);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_UserWithAPasswordOnANoticeFeed_ContainsNoValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.Publish(ScimPublicationMode.Notice);

        // Act
        await lab.CreateAsync(AliceWithAPassword);

        // Assert
        var claims = Assert.Single(await lab.EventsAsync(FeedLab.AllFeed));
        Assert.Equal(CreateNotice, EventUris(claims.GetProperty("events")));
        AssertNoSecret(claims);
    }

    // WHY: A Full event without the password would tell the recipient that it knows the whole change.
    [Theory]
    [DatabaseLines("PUT")]
    [DatabaseLines("PATCH")]
    [DatabaseLines("PATCH-TITLE")]
    public async Task WriteAsync_PasswordChangedOnACombinedFeed_SendsANoticeThatNamesOnlyThePath(
        int databaseLevel,
        int efLevel,
        string write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);

        // Act
        await WritePasswordAsync(lab, id, write);

        // Assert
        var claims = (await lab.EventsAsync(FeedLab.AllFeed))[1];
        var notice = Assert.Single(
            claims
                .GetProperty("events")
                .EnumerateObject()
                .ToArray());

        Assert.EndsWith(":notice", notice.Name, StringComparison.Ordinal);
        Assert.Contains(
            "password",
            notice
                .Value
                .GetProperty("attributes")
                .EnumerateArray()
                .Select(attribute => attribute.GetString()));

        AssertNoSecret(claims);
    }

    [Theory]
    [DatabaseLines("PUT")]
    [DatabaseLines("PATCH")]
    [DatabaseLines("PATCH-TITLE")]
    public async Task WriteAsync_PasswordChangedOnAFullOnlyFeed_BlocksTheEvent(
        int databaseLevel,
        int efLevel,
        string write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(Alice);
        lab.Publish(ScimPublicationMode.Full);

        // Act
        await WritePasswordAsync(lab, id, write);

        // Assert
        Assert.Equal(
            "unrepresentable",
            Assert.Single(await lab.BlocksAsync(FeedLab.AllFeed))
                .Reason);

        Assert.Single(await lab.EventsAsync(FeedLab.AllFeed));
    }

    private static Task WritePasswordAsync(
        FeedLab lab,
        string id,
        string write
    ) => write switch
    {
        "PUT" => lab.ReplaceAsync(id, AliceWithAPassword),
        "PATCH" => lab.PatchAsync(id, PasswordPatch),
        _ => lab.PatchAsync(id, PasswordAndTitlePatch),
    };

    private static void AssertNoSecret(
        JsonElement claims
    )
    {
        var text = claims.GetRawText();
        Assert.DoesNotContain(Secret, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("argon2", text, StringComparison.OrdinalIgnoreCase);
    }
}
