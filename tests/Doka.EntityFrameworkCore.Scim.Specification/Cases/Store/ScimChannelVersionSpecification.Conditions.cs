using Doka.Scim.Protocol.Conditions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelVersionSpecification<TServer>
{
    private const string AliceManager = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","title":"Manager"}
        """;

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutWithTheTagOfAAfterAnInvisibleWrite_Succeeds(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var a = ScimChannelHarness.Scope(fields, "a");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        var tag = await TagAsync(host, a, id, cancellationToken);
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        // Act
        var outcome = await ScimChannelHarness.ExecuteAsync(
            host,
            a,
            ScimHttpMethods.Put,
            id,
            AliceManager,
            new ScimConditionFields([tag], null, null, null),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        var read = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);
        Assert.Equal("Manager", ScimChannelHarness.Text(read, "title"));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutWithTheTagOfAAfterAVisibleWrite_RejectsWith412(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var a = ScimChannelHarness.Scope(fields, "a");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        var tag = await TagAsync(host, a, id, cancellationToken);
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "b"),
            id,
            TitlePatch,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.ExecuteAsync(
            host,
            a,
            ScimHttpMethods.Put,
            id,
            Alice,
            new ScimConditionFields([tag], null, null, null),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(ScimHttpStatusCodes.PreconditionFailed, rejected.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_GetWithTheTagOfAAfterAnInvisibleWrite_AnswersNotModified(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var a = ScimChannelHarness.Scope(fields, "a");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        var tag = await TagAsync(host, a, id, cancellationToken);
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        // Act
        var outcome = await ScimChannelHarness.ExecuteAsync(
            host,
            a,
            ScimHttpMethods.Get,
            id,
            string.Empty,
            new ScimConditionFields(null, [tag], null, null),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.NotModified, outcome.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_GetWithTheTagOfBAfterTheSameWrite_ReturnsTheRepresentation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var b = ScimChannelHarness.Scope(fields, "b");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, b, Alice, cancellationToken));
        var tag = await TagAsync(host, b, id, cancellationToken);
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        // Act
        var outcome = await ScimChannelHarness.ExecuteAsync(
            host,
            b,
            ScimHttpMethods.Get,
            id,
            string.Empty,
            new ScimConditionFields(null, [tag], null, null),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnLastModified_UsesTheValuesOfTheRequestingChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var a = ScimChannelHarness.Scope(fields, "a");
        var b = ScimChannelHarness.Scope(fields, "b");
        var created = await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken);
        var id = ScimChannelHarness.Id(created);
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        var filter = "meta.lastModified gt \"" + ScimChannelHarness.Meta(created, "created") + "\"";

        // Act
        var seenByA = await ScimChannelHarness.SearchAsync(host, a, filter, null, cancellationToken);
        var seenByB = await ScimChannelHarness.SearchAsync(host, b, filter, null, cancellationToken);

        // Assert
        Assert.Empty(seenByA);
        Assert.Equal([id], seenByB);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortByLastModified_UsesTheValuesOfTheRequestingChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var a = ScimChannelHarness.Scope(fields, "a");
        var b = ScimChannelHarness.Scope(fields, "b");
        var first = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        var second = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Bob, cancellationToken));
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            first,
            NickNamePatch,
            cancellationToken);

        // Act
        var orderOfA = await ScimChannelHarness.SearchAsync(
            host,
            a,
            "title pr",
            "meta.lastModified",
            cancellationToken);

        var orderOfB = await ScimChannelHarness.SearchAsync(
            host,
            b,
            "title pr",
            "meta.lastModified",
            cancellationToken);

        // Assert
        Assert.Equal([first, second], orderOfA);
        Assert.Equal([second, first], orderOfB);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_LastModifiedOfAChannel_EqualsTheValueOfItsRead(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var a = ScimChannelHarness.Scope(fields, "a");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        await ScimChannelHarness.PatchAsync(host, a, id, TitlePatch, cancellationToken);
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        var read = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);

        // Act
        var found = await ScimChannelHarness.SearchUsersAsync(
            host,
            a,
            "userName eq \"alice\"",
            null,
            "meta.lastModified",
            cancellationToken);

        // Assert
        Assert.Equal(
            DateTimeOffset.Parse(ScimChannelHarness.Meta(read, "lastModified"), CultureInfo.InvariantCulture),
            Assert
                .Single(found)
                .GetProperty(ScimAttributeNames.Meta)
                .GetProperty(ScimAttributeNames.LastModified)
                .GetDateTimeOffset());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortByVersion_FollowsTheVersionsOfTheRequestingChannel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var a = ScimChannelHarness.Scope(fields, "a");
        var w = ScimChannelHarness.Scope(fields, "w");
        foreach (var name in new[]
            {
                "alice",
                "bob",
                "carol",
                "dave",
                "erin",
            })
        {
            var id = ScimChannelHarness.Id(
                await ScimChannelHarness.CreateAsync(host, a, Alice.Replace("alice", name), cancellationToken));

            await ScimChannelHarness.PatchAsync(host, w, id, NickNamePatch, cancellationToken);
        }

        // Act
        var sorted = await ScimChannelHarness.SearchUsersAsync(
            host,
            a,
            "title pr",
            "meta.version",
            "meta.version",
            cancellationToken);

        // Assert
        var versions = sorted
            .Select(user => user
                    .GetProperty(ScimAttributeNames.Meta)
                    .GetProperty(ScimAttributeNames.Version)
                    .GetString()
                ?? string.Empty)
            .ToArray();

        Assert.Equal(
            versions
                .Order(Comparer<string>.Create(ScimStringComparison.CompareKeys))
                .ToArray(),
            versions);
    }
}
