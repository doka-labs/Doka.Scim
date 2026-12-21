namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelTypeValueSpecification<TServer>
{
    private const string Bob = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob","emails":[
        {"type":"other","value":"b@other.example"}]}
        """;

    [Theory]
    [DatabaseLines("emails.value eq \"a@other.example\"")]
    [DatabaseLines("emails[type eq \"other\"]")]
    [DatabaseLines("emails[value eq \"a@other.example\"]")]
    [DatabaseLines("emails.type eq \"other\"")]
    public async Task SearchAsync_FilterOnAHiddenElement_FindsNothing(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var ids = await ScimChannelHarness.SearchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            filter,
            null,
            cancellationToken);

        // Assert
        Assert.Empty(ids);
    }

    [Theory]
    [DatabaseLines("emails.value eq \"a@work.example\"")]
    [DatabaseLines("emails[type eq \"WORK\"]")]
    [DatabaseLines("emails[value eq \"a@work.example\"]")]
    [DatabaseLines("emails.type eq \"work\"")]
    public async Task SearchAsync_FilterOnAVisibleElement_FindsTheUser(
        int databaseLevel,
        int efLevel,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var ids = await ScimChannelHarness.SearchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            filter,
            null,
            cancellationToken);

        // Assert
        Assert.Equal([id], ids);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_StoreSnapshotsOfAChannelGrantedOneTypeValue_CarryOnlyTheElementsOfThatType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        await CreateAsync(host, fields, Alice, cancellationToken);
        Assert.True(ScimFilterParser.TryParse("userName eq \"alice\"", out var filter, out _));
        var request = new ScimIdentitySearchRequest(
            ScimChannelHarness.Scope(fields, "w"),
            ScimIdentityResourceTypes.User,
            filter,
            null,
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null,
            CanReadSchema: _ => true);

        // Act
        await using var read = host.Provider.CreateAsyncScope();
        var page = await read
            .ServiceProvider
            .GetRequiredService<IScimIdentitySearch>()
            .SearchAsync(request, cancellationToken);

        // Assert
        var snapshot = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots));
        Assert.Equal(["work=a@work.example"], Emails(snapshot.Resource));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_PresenceOfTheAttribute_SkipsAUserWithOnlyHiddenElements(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var alice = await CreateAsync(host, fields, Alice, cancellationToken);
        await CreateAsync(host, fields, Bob, cancellationToken);

        // Act
        var ids = await ScimChannelHarness.SearchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            "emails pr",
            null,
            cancellationToken);

        // Assert
        Assert.Equal([alice], ids);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortByAnAttributeWithHiddenElements_OrdersByTheVisibleElements(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var (first, second) = await SortedUsersAsync(host, fields, cancellationToken);

        // Act
        var ids = await ScimChannelHarness.SearchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            "userName pr",
            "emails.value",
            cancellationToken);

        // Assert
        Assert.Equal([second, first], ids);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortByAnAttributeWithEveryElementVisible_OrdersByTheFirstElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var (first, second) = await SortedUsersAsync(host, fields, cancellationToken);

        // Act
        var ids = await ScimChannelHarness.SearchAsync(
            host,
            ScimChannelHarness.Scope(fields, "all"),
            "userName pr",
            "emails.value",
            cancellationToken);

        // Assert
        Assert.Equal([first, second], ids);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnAnIndirectGroupOfAChannelGrantedDirectGroups_FindsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var (_, outer) = await NestedGroupsAsync(host, fields, cancellationToken);

        // Act
        var ids = await ScimChannelHarness.SearchAsync(
            host,
            ScimChannelHarness.Scope(fields, "g"),
            "groups.value eq \"" + outer + "\"",
            null,
            cancellationToken);

        // Assert
        Assert.Empty(ids);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_FilterOnADirectGroupOfAChannelGrantedDirectGroups_FindsTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var (inner, _) = await NestedGroupsAsync(host, fields, cancellationToken);

        // Act
        var ids = await ScimChannelHarness.SearchAsync(
            host,
            ScimChannelHarness.Scope(fields, "g"),
            "groups.value eq \"" + inner + "\"",
            null,
            cancellationToken);

        // Assert
        Assert.Single(ids);
    }

    /// <summary>
    ///     Stores alice as a member of an inner group that is a member of an outer group, so that alice belongs to
    ///     the inner group directly and to the outer group indirectly.
    /// </summary>
    private static async Task<(string Inner, string Outer)> NestedGroupsAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        CancellationToken cancellationToken
    )
    {
        var alice = await CreateAsync(host, fields, Alice, cancellationToken);
        var inner = await CreateGroupAsync(host, fields, "Inner", alice, cancellationToken);
        var outer = await CreateGroupAsync(host, fields, "Outer", inner, cancellationToken);

        return (inner, outer);
    }

    private static async Task<string> CreateGroupAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        string name,
        string member,
        CancellationToken cancellationToken
    )
    {
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"{{name}}",
            "members":[{"value":"{{member}}"}]}
            """;

        await using var write = host.Provider.CreateAsyncScope();
        var created = await write
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                ScimChannelHarness.Scope(fields, "all"),
                ScimIdentityResourceTypes.Group,
                ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(body), ScimIdentityResourceTypes.Group),
                cancellationToken);

        return ScimChannelHarness.Id(created);
    }

    /// <summary>
    ///     Stores two users whose hidden first emails sort them one way and whose visible work emails the other.
    /// </summary>
    private static async Task<(string First, string Second)> SortedUsersAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        CancellationToken cancellationToken
    )
    {
        var first = await CreateAsync(
            host,
            fields,
            Sorted("carol", "a@other.example", "y@work.example"),
            cancellationToken);

        var second = await CreateAsync(
            host,
            fields,
            Sorted("dave", "z@other.example", "m@work.example"),
            cancellationToken);

        return (first, second);
    }

    private static string Sorted(
        string userName,
        string other,
        string work
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}","emails":[
        {"type":"other","value":"{{other}}"},{"type":"work","value":"{{work}}"}]}
        """;
}
