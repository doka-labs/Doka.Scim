namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelVersionSpecification<TServer>
{
    private const string Admins = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Admins"}
        """;

    /// <summary>
    ///     Channel g reads the direct group memberships of a user and group members; channel a reads neither.
    /// </summary>
    private static ScimTestChannelFields MembershipFields() => new ScimTestChannelFields()
        .With("a", ["userName", "title"])
        .With("g", ["groups[type eq \"direct\"]", "members"]);

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_WriteWithoutAChannel_ChangesTheVersionOfEveryChannel(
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
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        await ScimChannelHarness.PatchAsync(host, a, id, TitlePatch, cancellationToken);
        var beforeA = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);
        var beforeW = await ScimChannelHarness.GetAsync(host, w, id, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            new ScimProvisioningScope(a.TenantId, a.SourceId, "host"),
            id,
            NickNamePatch,
            cancellationToken);

        // Assert
        var afterA = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);
        var afterW = await ScimChannelHarness.GetAsync(host, w, id, cancellationToken);
        Assert.NotEqual(beforeA.Revision, afterA.Revision);
        Assert.NotEqual(beforeW.Revision, afterW.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GroupWithAMember_ChangesOnlyTheVersionOfTheChannelThatReadsGroups(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = MembershipFields();
        var a = ScimChannelHarness.Scope(fields, "a");
        var g = ScimChannelHarness.Scope(fields, "g");
        var id = ScimChannelHarness.Id(await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken));
        var beforeA = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);
        var beforeG = await ScimChannelHarness.GetAsync(host, g, id, cancellationToken);
        var group = Encoding.UTF8.GetBytes(Admins.Replace("}", ",\"members\":[{\"value\":\"" + id + "\"}]}"));

        // Act
        await using (var write = host.Provider.CreateAsyncScope())
        {
            await write
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    g,
                    ScimIdentityResourceTypes.Group,
                    ScimResourceInputValidator.Parse(group, ScimIdentityResourceTypes.Group),
                    cancellationToken);
        }

        // Assert
        var afterA = await ScimChannelHarness.GetAsync(host, a, id, cancellationToken);
        var afterG = await ScimChannelHarness.GetAsync(host, g, id, cancellationToken);
        Assert.Equal(beforeA.Revision, afterA.Revision);
        Assert.NotEqual(beforeG.Revision, afterG.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_UserWithOriginsAndChannelVersions_RemovesTheUser(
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
        await ScimChannelHarness.PatchAsync(host, b, id, TitlePatch, cancellationToken);

        // Act
        await using (var delete = host.Provider.CreateAsyncScope())
        {
            await delete
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .DeleteAsync(b, ScimIdentityResourceTypes.User, id, null, cancellationToken);
        }

        // Assert
        await using var read = host.Provider.CreateAsyncScope();
        Assert.Null(
            await read
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(b, ScimIdentityResourceTypes.User, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnTheVersionOfAAfterAnInvisibleWrite_FindsTheUser(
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
        await ScimChannelHarness.CreateAsync(host, a, Alice, cancellationToken);
        var version = Assert.Single(
            await ScimChannelHarness.SearchVersionsAsync(host, a, "userName eq \"alice\"", cancellationToken));

        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            await SingleIdAsync(host, a, cancellationToken),
            NickNamePatch,
            cancellationToken);

        // Act
        var found = await ScimChannelHarness.SearchVersionsAsync(
            host,
            a,
            "meta.version eq " + JsonSerializer.Serialize(version),
            cancellationToken);

        // Assert
        Assert.Equal([version], found);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnTheVersionOfBAfterTheSameWrite_FindsNothing(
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
        await ScimChannelHarness.CreateAsync(host, b, Alice, cancellationToken);
        var version = Assert.Single(
            await ScimChannelHarness.SearchVersionsAsync(host, b, "userName eq \"alice\"", cancellationToken));

        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            await SingleIdAsync(host, b, cancellationToken),
            NickNamePatch,
            cancellationToken);

        // Act
        var found = await ScimChannelHarness.SearchVersionsAsync(
            host,
            b,
            "meta.version eq " + JsonSerializer.Serialize(version),
            cancellationToken);

        // Assert
        Assert.Empty(found);
    }

    private static async Task<string> SingleIdAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    ) => Assert.Single(
        await ScimChannelHarness.SearchAsync(host, scope, "userName eq \"alice\"", null, cancellationToken));
}
