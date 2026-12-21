namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     The configured rank per field decides which channel keeps a value: a higher rank overwrites, a lower rank
///     fills an empty field or one of an equal or lower rank, and within one rank the last writer wins.
/// </summary>
public abstract partial class ScimChannelRankSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Alice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}
        """;

    private const string AliceEngineer = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","title":"Engineer"}
        """;

    private const string AliceWithWorkEmail = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice",
        "emails":[{"type":"work","value":"alice@work.example"}]}
        """;

    protected ScimChannelRankSpecification(
        TServer server
    ) : base(server) { }

    private static ScimTestChannelFields Ranked() => new ScimTestChannelFields()
        .With(
            "scim",
            ["*"],
            ("title", 2),
            ("emails", 2),
            ("emails[type eq \"work\"]", 2),
            ("emails[type eq \"home\"]", 2))
        .With(
            "file",
            ["*"],
            ("title", 1),
            ("emails", 1),
            ("emails[type eq \"work\"]", 1),
            ("emails[type eq \"home\"]", 1));

    private static ScimTestChannelFields Equal() => new ScimTestChannelFields()
        .With("first", ["*"], ("title", 1))
        .With("second", ["*"], ("title", 1));

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_HigherRankOnALowerRankValue_Overwrites(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "file"),
                AliceEngineer,
                cancellationToken));

        // Act
        var updated = await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "scim"),
            id,
            Replace("title", "Manager"),
            cancellationToken);

        // Assert
        Assert.Equal("Manager", ScimChannelHarness.Text(updated, "title"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankOnAnEmptyField_FillsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "scim"),
                Alice,
                cancellationToken));

        // Act
        var updated = await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace("title", "Engineer"),
            cancellationToken);

        // Assert
        Assert.Equal("Engineer", ScimChannelHarness.Text(updated, "title"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankWithADifferentValue_RejectsWith403AndKeepsTheValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, scim, AliceEngineer, cancellationToken));

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace("title", "Manager"),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(ScimHttpStatusCodes.Forbidden, rejected.Status);
        var stored = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken);
        Assert.Equal("Engineer", ScimChannelHarness.Text(stored, "title"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankAfterAHigherRankWrite_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var file = ScimChannelHarness.Scope(fields, "file");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, file, AliceEngineer, cancellationToken));

        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "scim"),
            id,
            Replace("title", "Manager"),
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            file,
            id,
            Replace("title", "Engineer"),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(ScimHttpStatusCodes.Forbidden, rejected.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_LowerRankOmittingAHigherRankValue_RejectsWith403AndKeepsTheValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, scim, AliceEngineer, cancellationToken));

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.ReplaceAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Alice,
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(ScimHttpStatusCodes.Forbidden, rejected.Status);
        var stored = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken);
        Assert.Equal("Engineer", ScimChannelHarness.Text(stored, "title"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankWithAnEqualValueByCaseExact_IsAcceptedAndKeepsTheStoredValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "scim"),
                AliceEngineer,
                cancellationToken));

        // Act
        var updated = await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace("title", "ENGINEER"),
            cancellationToken);

        // Assert
        Assert.Equal("Engineer", ScimChannelHarness.Text(updated, "title"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankAfterItsEqualValue_StillRejectsADifferentValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var file = ScimChannelHarness.Scope(fields, "file");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "scim"),
                AliceEngineer,
                cancellationToken));

        await ScimChannelHarness.PatchAsync(host, file, id, Replace("title", "engineer"), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            file,
            id,
            Replace("title", "Manager"),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(ScimHttpStatusCodes.Forbidden, rejected.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_EqualRanks_LetTheLastWriterWin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Equal();
        var first = ScimChannelHarness.Scope(fields, "first");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, first, AliceEngineer, cancellationToken));

        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "second"),
            id,
            Replace("title", "Manager"),
            cancellationToken);

        // Act
        var updated = await ScimChannelHarness.PatchAsync(
            host,
            first,
            id,
            Replace("title", "Director"),
            cancellationToken);

        // Assert
        Assert.Equal("Director", ScimChannelHarness.Text(updated, "title"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankOnAnotherTypeValue_WritesItsElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "scim"),
                AliceWithWorkEmail,
                cancellationToken));

        // Act
        var updated = await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            AddEmail("home", "alice@home.example"),
            cancellationToken);

        // Assert
        Assert.Equal(
            ["alice@home.example", "alice@work.example"],
            updated
                .Resource
                .GetProperty("emails")
                .EnumerateArray()
                .Select(email => email
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankOnTheTypeValueOfAHigherRank_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked();
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "scim"),
                AliceWithWorkEmail,
                cancellationToken));

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            AddEmail("work", "alice@other.example"),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(ScimHttpStatusCodes.Forbidden, rejected.Status);
    }

    private static string Replace(
        string path,
        string value
    ) => "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:PatchOp\"],\"Operations\":[{\"op\":\"replace\","
        + "\"path\":\""
        + path
        + "\",\"value\":\""
        + value
        + "\"}]}";

    private static string Remove(
        string path
    ) => "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:PatchOp\"],\"Operations\":[{\"op\":\"remove\","
        + "\"path\":\""
        + path
        + "\"}]}";

    private static string AddEmail(
        string type,
        string value
    ) => "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:PatchOp\"],\"Operations\":[{\"op\":\"add\","
        + "\"path\":\"emails\",\"value\":[{\"type\":\""
        + type
        + "\",\"value\":\""
        + value
        + "\"}]}]}";
}
