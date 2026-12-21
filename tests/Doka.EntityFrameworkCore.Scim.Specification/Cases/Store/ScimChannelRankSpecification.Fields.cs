namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelRankSpecification<TServer>
{
    private const string AliceWithNameAndDepartment = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"alice",
        "name":{"givenName":"Alice"},
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"department":"Sales"}}
        """;

    private const string Department = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department";

    private static ScimTestChannelFields Structured() => new ScimTestChannelFields()
        .With("scim", ["*"], ("name.givenName", 2), ("name.familyName", 2), (Department, 2))
        .With("file", ["*"], ("name.givenName", 1), ("name.familyName", 1), (Department, 1));

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ChannelWithRankedFields_RecordsTheChannelAsTheOriginOfEachField(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var scim = ScimChannelHarness.Scope(Structured(), "scim");

        // Act
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, scim, AliceWithNameAndDepartment, cancellationToken));

        // Assert
        Assert.Equal(
            ["department=scim", "name.givenName=scim", "userName=scim"],
            await ScimChannelHarness.OriginsAsync(host, scim, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ChannelClearingAField_RemovesItsOrigin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var scim = ScimChannelHarness.Scope(Structured(), "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(host, scim, AliceWithNameAndDepartment, cancellationToken));

        // Act
        await ScimChannelHarness.PatchAsync(host, scim, id, Remove("name.givenName"), cancellationToken);

        // Assert
        Assert.Equal(
            ["department=scim", "userName=scim"],
            await ScimChannelHarness.OriginsAsync(host, scim, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankOnASubAttributeOfAHigherRank_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Structured();
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "scim"),
                AliceWithNameAndDepartment,
                cancellationToken));

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace("name.givenName", "Alicia"),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(ScimHttpStatusCodes.Forbidden, rejected.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankOnAnEmptySiblingSubAttribute_WritesIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Structured();
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "scim"),
                AliceWithNameAndDepartment,
                cancellationToken));

        // Act
        var updated = await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace("name.familyName", "Smith"),
            cancellationToken);

        // Assert
        var name = updated.Resource.GetProperty("name");
        Assert.Equal(
            "Alice",
            name
                .GetProperty("givenName")
                .GetString());

        Assert.Equal(
            "Smith",
            name
                .GetProperty("familyName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LowerRankOnAnExtensionAttributeOfAHigherRank_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Structured();
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "scim"),
                AliceWithNameAndDepartment,
                cancellationToken));

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            Replace(Department, "Support"),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimChannelRankRefusal>(failure);
        Assert.Equal(ScimHttpStatusCodes.Forbidden, rejected.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_HigherRankWithAnEqualValueByCaseExact_TakesTheOrigin(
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
            Replace("title", "ENGINEER"),
            cancellationToken);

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
    public async Task PatchAsync_ChannelIdOfTheLongestLength_StoresItsOriginAndVersion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var channel = new string('\u00e9', 128);
        var scope = ScimChannelHarness.Scope(new ScimTestChannelFields().With(channel, ["*"]), channel);
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, scope, Alice, cancellationToken));
        var before = await ScimChannelHarness.GetAsync(host, scope, id, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(host, scope, id, Replace("title", "Engineer"), cancellationToken);

        // Assert
        var after = await ScimChannelHarness.GetAsync(host, scope, id, cancellationToken);
        Assert.NotEqual(before.Revision, after.Revision);
        Assert.Equal(
            ["title=" + channel, "userName=" + channel],
            await ScimChannelHarness.OriginsAsync(host, scope, id, cancellationToken));
    }
}
