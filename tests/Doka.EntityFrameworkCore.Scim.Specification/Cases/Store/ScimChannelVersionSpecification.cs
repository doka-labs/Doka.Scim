using Doka.Scim.Protocol.Conditions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A write raises the version and sets the modification time of every channel that may read a changed field;
///     every other channel keeps both, and a channel without a visible change reports its creation time.
/// </summary>
public abstract partial class ScimChannelVersionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Alice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","title":"Engineer"}
        """;

    private const string Bob = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob","title":"Engineer"}
        """;

    private const string NickNamePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"nickName","value":"Al"}]}
        """;

    private const string TitlePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"title","value":"Manager"}]}
        """;

    protected ScimChannelVersionSpecification(
        TServer server
    ) : base(server) { }

    /// <summary>
    ///     Channel a reads userName and title, channel b reads every field, and channel w writes the nick name.
    /// </summary>
    private static ScimTestChannelFields Fields() => new ScimTestChannelFields()
        .With("a", ["userName", "title"])
        .With("b", ["*"])
        .With("w", ["nickName"]);

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FieldOnlyChannelBReads_ChangesTheVersionTagAndModificationTimeOfB(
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
        var before = await ScimChannelHarness.GetAsync(host, b, id, cancellationToken);
        var beforeTag = await TagAsync(host, b, id, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        // Assert
        var after = await ScimChannelHarness.GetAsync(host, b, id, cancellationToken);
        Assert.NotEqual(before.Revision, after.Revision);
        Assert.NotEqual(
            ScimChannelHarness.Meta(before, "lastModified"),
            ScimChannelHarness.Meta(after, "lastModified"));

        Assert.NotEqual(beforeTag, await TagAsync(host, b, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FieldOnlyChannelBReads_KeepsTheVersionTagAndModificationTimeOfA(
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
        var before = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);
        var beforeTag = await TagAsync(host, a, id, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        // Assert
        var after = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(ScimChannelHarness.Meta(before, "lastModified"), ScimChannelHarness.Meta(after, "lastModified"));

        Assert.Equal(beforeTag, await TagAsync(host, a, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_InvisibleWriteAfterAVisibleOne_KeepsTheVersionOfA(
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
        var before = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        // Assert
        var after = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(ScimChannelHarness.Meta(before, "lastModified"), ScimChannelHarness.Meta(after, "lastModified"));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ChannelWithoutAVisibleChange_ReportsLastModifiedEqualToCreated(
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
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            NickNamePatch,
            cancellationToken);

        // Act
        var read = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);

        // Assert
        Assert.Equal(ScimChannelHarness.Meta(read, "created"), ScimChannelHarness.Meta(read, "lastModified"));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ChannelWithAVisibleChange_ReportsLastModifiedAfterCreated(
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

        // Act
        var read = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);

        // Assert
        Assert.True(
            DateTimeOffset.Parse(ScimChannelHarness.Meta(read, "lastModified"), CultureInfo.InvariantCulture)
            > DateTimeOffset.Parse(ScimChannelHarness.Meta(read, "created"), CultureInfo.InvariantCulture));
    }

    private static async Task<string> TagAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string id,
        CancellationToken cancellationToken
    )
    {
        var outcome = await ScimChannelHarness.ExecuteAsync(
            host,
            scope,
            ScimHttpMethods.Get,
            id,
            string.Empty,
            ScimConditionFields.None,
            cancellationToken);

        return Assert.IsType<ScimSelectedRepresentation>(outcome.Representation)
            .EntityTag;
    }
}
