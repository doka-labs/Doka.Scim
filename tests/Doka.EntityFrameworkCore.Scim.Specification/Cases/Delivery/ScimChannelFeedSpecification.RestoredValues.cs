namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A value that equals the stored one is kept in its stored spelling, also in the published event.</summary>
public abstract partial class ScimChannelFeedSpecification<TServer>
{
    private const string AliceInFull = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"alice",
        "name":{"familyName":"Smith","givenName":"Alice"},
        "emails":[{"value":"alice@work.example","type":"work","display":"Office"}],
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"department":"Sales"}}
        """;

    private const string UserNameSent = """{"op":"replace","path":"userName","value":"ALICE"}""";
    private const string UserNameKept = """{"op":"replace","path":"userName","value":"alice"}""";

    private const string FamilyNameSent = """{"op":"replace","value":{"name":{"familyName":"SMITH"}}}""";
    private const string FamilyNameKept = """{"op":"replace","path":"name.familyName","value":"Smith"}""";

    private const string DepartmentSent = """
        {"op":"replace","path":"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department","value":"SALES"}
        """;

    private const string DepartmentKept = """
        {"op":"replace","path":"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department","value":"Sales"}
        """;

    private const string DisplaySent = """
        {"op":"replace","path":"emails[type eq \"work\"].display","value":"OFFICE"}
        """;

    private const string EmailsKept = """
        {"op":"replace","path":"emails","value":[{"value":"alice@work.example","type":"work","display":"Office"}]}
        """;

    /// <summary>
    ///     The writer may not replace the stored value, either because it has no right to the field or because a
    ///     channel of a higher rank wrote it. It sends an equal value and changes the nickname.
    /// </summary>
    [Theory]
    [DatabaseLines(true, UserNameSent, UserNameKept)]
    [DatabaseLines(true, FamilyNameSent, FamilyNameKept)]
    [DatabaseLines(true, DepartmentSent, DepartmentKept)]
    [DatabaseLines(true, DisplaySent, EmailsKept)]
    [DatabaseLines(false, UserNameSent, UserNameKept)]
    [DatabaseLines(false, FamilyNameSent, FamilyNameKept)]
    [DatabaseLines(false, DepartmentSent, DepartmentKept)]
    [DatabaseLines(false, DisplaySent, EmailsKept)]
    public async Task PatchAsync_EqualValueKeptBesideAChange_SendsTheStoredSpellingToAStrictFullFeed(
        int databaseLevel,
        int efLevel,
        bool guarded,
        string sent,
        string kept
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(lab.Lead, AliceInFull);
        lab.RequireFullEvents();

        // Act
        await lab.PatchAsync(
            guarded
                ? lab.Guarded
                : lab.Writer,
            id,
            WithNickName(sent));

        // Assert
        var operations = PatchOperations((await lab.EventsAsync(FeedLab.AllFeed))[1]);

        Assert.Equal(3, operations.Length);
        Assert.True(
            JsonElement.DeepEquals(JsonElement.Parse(kept), operations[2]),
            "The event ends with "
            + operations[2]
                .GetRawText());
    }

    /// <summary>A value resent as it is stored needs no further operation beside the ones of the client.</summary>
    [Theory]
    [DatabaseLines(true, UserNameKept)]
    [DatabaseLines(true, EmailsKept)]
    [DatabaseLines(false, UserNameKept)]
    [DatabaseLines(false, EmailsKept)]
    public async Task PatchAsync_StoredSpellingResentBesideAChange_AddsNoOperation(
        int databaseLevel,
        int efLevel,
        bool guarded,
        string sent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(lab.Lead, AliceInFull);
        lab.RequireFullEvents();

        // Act
        await lab.PatchAsync(
            guarded
                ? lab.Guarded
                : lab.Writer,
            id,
            WithNickName(sent));

        // Assert
        Assert.Equal(
            2,
            PatchOperations((await lab.EventsAsync(FeedLab.AllFeed))[1])
                .Length);
    }

    /// <summary>The provider names the whole list; a feed for one type value still gets only its part.</summary>
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_KeptElementOfAnUnreadableType_SendsAFullEventWithoutThatElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        lab.OfferWorkFeed();
        var id = await lab.CreateAsync(lab.Lead, AliceWithTwoEmails);
        lab.RequireFullEvents();

        // Act
        await lab.PatchAsync(
            lab.Writer,
            id,
            WithNickName("""{"op":"replace","path":"emails[type eq \"home\"].value","value":"ALICE@home.example"}"""));

        // Assert
        var work = (await lab.EventsAsync(FeedLab.WorkFeed))[1];
        Assert.Contains(
            PatchOperations(work),
            operation => operation
                .GetRawText()
                .Contains("nickName"));

        Assert.DoesNotContain("home", work.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_EqualValueKeptBesideAChange_SendsTheStoredSpellingToAStrictFullFeed(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await FeedLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateAsync(lab.Lead, AliceInFull);
        lab.RequireFullEvents();

        // Act
        await lab.ReplaceAsync(
            lab.Writer,
            id,
            AliceInFull
                .Replace(
                    "\"userName\":\"alice\"",
                    "\"userName\":\"ALICE\",\"nickName\":\"Al\"",
                    StringComparison.Ordinal)
                .Replace("Office", "OFFICE", StringComparison.Ordinal));

        // Assert
        var data = (await lab.EventsAsync(FeedLab.AllFeed))[1]
            .GetProperty("events")
            .GetProperty("urn:ietf:params:scim:event:prov:put:full")
            .GetProperty("data");

        Assert.Equal(
            ("alice", "Al", "Office"),
            (data
                .GetProperty("userName")
                .GetString(), data
                .GetProperty("nickName")
                .GetString(), Assert
                .Single(
                    data
                        .GetProperty("emails")
                        .EnumerateArray())
                .GetProperty("display")
                .GetString()));
    }

    private static string WithNickName(
        string operation
    ) => "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:PatchOp\"],\"Operations\":["
        + operation
        + ",{\"op\":\"replace\",\"path\":\"nickName\",\"value\":\"Al\"}]}";

    private static JsonElement[] PatchOperations(
        JsonElement published
    ) => published
        .GetProperty("events")
        .GetProperty("urn:ietf:params:scim:event:prov:patch:full")
        .GetProperty("data")
        .GetProperty("Operations")
        .EnumerateArray()
        .ToArray();
}
