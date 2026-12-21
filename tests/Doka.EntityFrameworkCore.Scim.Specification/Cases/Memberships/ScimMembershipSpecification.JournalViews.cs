namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_ParentRenamedAndEdgesRemoved_JournalsOneMembershipEntryPerAffectedUser(
        int databaseLevel,
        int efLevel,
        bool custom
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var lab = await JournalViewLab.StartAsync(MemberOptions(database, connection), custom);

        // Act
        await lab.RenameParentAsync();

        // Assert
        Assert.Equal(3, (await lab.ReadJournalAsync()).Count);
    }

    [Theory]
    [DatabaseLines(false, "removed")]
    [DatabaseLines(false, "indirect")]
    [DatabaseLines(false, "retained")]
    [DatabaseLines(true, "removed")]
    [DatabaseLines(true, "indirect")]
    [DatabaseLines(true, "retained")]
    public async Task ReplaceAsync_ParentRenamedAndEdgesRemoved_JournalsTheUserWithItsNextRevision(
        int databaseLevel,
        int efLevel,
        bool custom,
        string role
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var lab = await JournalViewLab.StartAsync(MemberOptions(database, connection), custom);
        var before = await lab.ReadUserAsync(role);

        // Act
        await lab.RenameParentAsync();

        // Assert
        var entry = (await lab.ReadJournalAsync())[lab.Ids[role]];
        var after = await lab.ReadUserAsync(role);
        Assert.Equal(lab.UserType.Name, entry.ResourceType);
        Assert.Equal(lab.UserType.BaseSchema.Id, entry.SchemaId);
        Assert.Equal(lab.ViewScope.ActorId, entry.ActorId);
        Assert.Equal(before.Revision, entry.PreviousRevision);
        Assert.Equal(before.Revision + 1, entry.Revision);
        Assert.Equal(after.Revision, entry.Revision);
    }

    [Theory]
    [DatabaseLines(false, "removed")]
    [DatabaseLines(false, "indirect")]
    [DatabaseLines(false, "retained")]
    [DatabaseLines(true, "removed")]
    [DatabaseLines(true, "indirect")]
    [DatabaseLines(true, "retained")]
    public async Task ReplaceAsync_ParentRenamedAndEdgesRemoved_JournalsTheGroupDisplaysBeforeAndAfter(
        int databaseLevel,
        int efLevel,
        bool custom,
        string role
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var lab = await JournalViewLab.StartAsync(MemberOptions(database, connection), custom);
        var before = await lab.ReadUserAsync(role);

        // Act
        await lab.RenameParentAsync();

        // Assert
        var entry = (await lab.ReadJournalAsync())[lab.Ids[role]];
        var after = await lab.ReadUserAsync(role);
        using var payload = JsonDocument.Parse(Assert.IsType<string>(entry.ReleasedValues, exactMatch: false));
        var leaf = Assert.Single(payload.RootElement.EnumerateObject());
        Assert.Equal("groups.display", leaf.Name);
        Assert.True(JsonElement.DeepEquals(JournalViewLab.Displays(before), leaf.Value.GetProperty("Before")));
        Assert.True(JsonElement.DeepEquals(JournalViewLab.Displays(after), leaf.Value.GetProperty("After")));
    }

    [Theory]
    [DatabaseLines(false, "removed", "direct")]
    [DatabaseLines(false, "indirect", "direct")]
    [DatabaseLines(false, "retained", "indirect")]
    [DatabaseLines(true, "removed", "direct")]
    [DatabaseLines(true, "indirect", "direct")]
    [DatabaseLines(true, "retained", "indirect")]
    public async Task GetAsync_UserBelowTheParentBeforeTheRename_ReportsItsMembershipType(
        int databaseLevel,
        int efLevel,
        bool custom,
        string role,
        string expected
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var lab = await JournalViewLab.StartAsync(MemberOptions(database, connection), custom);

        // Act
        var before = await lab.ReadUserAsync(role);

        // Assert
        Assert.Equal(
            expected,
            JournalViewLab
                .Link(before, lab.Ids["parent"])
                .GetProperty("type")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_MemberRemovedFromTheParent_LeavesTheUserWithoutGroups(
        int databaseLevel,
        int efLevel,
        bool custom
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var lab = await JournalViewLab.StartAsync(MemberOptions(database, connection), custom);

        // Act
        await lab.RenameParentAsync();

        // Assert
        var after = await lab.ReadUserAsync("removed");
        Assert.False(after.Resource.TryGetProperty("groups", out _));
    }

    [Theory]
    [DatabaseLines(false, "indirect", 2)]
    [DatabaseLines(false, "retained", 3)]
    [DatabaseLines(true, "indirect", 2)]
    [DatabaseLines(true, "retained", 3)]
    public async Task ReplaceAsync_ParentRenamed_LinksTheChildMemberIndirectlyUnderTheNewName(
        int databaseLevel,
        int efLevel,
        bool custom,
        string role,
        int links
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var lab = await JournalViewLab.StartAsync(MemberOptions(database, connection), custom);

        // Act
        await lab.RenameParentAsync();

        // Assert
        var after = await lab.ReadUserAsync(role);
        Assert.Equal(
            links,
            after
                .Resource
                .GetProperty("groups")
                .GetArrayLength());

        var parentLink = JournalViewLab.Link(after, lab.Ids["parent"]);
        Assert.Equal(
            "indirect",
            parentLink
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "after",
            parentLink
                .GetProperty("display")
                .GetString());

        Assert.Equal(
            lab.GroupType.Endpoint.TrimStart('/') + "/" + lab.Ids["parent"],
            parentLink
                .GetProperty("$ref")
                .GetString());

        var childLink = JournalViewLab.Link(after, lab.Ids["child"]);
        Assert.Equal(
            "direct",
            childLink
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "child",
            childLink
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_ParentRenamed_KeepsTheDirectLinkToTheNamesakeGroup(
        int databaseLevel,
        int efLevel,
        bool custom
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var lab = await JournalViewLab.StartAsync(MemberOptions(database, connection), custom);

        // Act
        await lab.RenameParentAsync();

        // Assert
        var namesakeLink = JournalViewLab.Link(await lab.ReadUserAsync("retained"), lab.Ids["namesake"]);
        Assert.Equal(
            "direct",
            namesakeLink
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            "before",
            namesakeLink
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_DirectMemberBecomesIndirect_JournalsTheChangedMembershipType(
        int databaseLevel,
        int efLevel,
        bool custom
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var lab = await JournalViewLab.StartAsync(MemberOptions(database, connection), custom);

        // Act
        await lab.RenameParentAsync();

        // Assert
        var entry = (await lab.ReadJournalAsync())[lab.Ids["indirect"]];
        Assert.Contains("groups.type", entry.ChangedAttributes.Split(' '));
    }

    private static DbContextOptions MemberOptions(
        ScimTestDatabase database,
        DbConnection connection
    ) => database
        .UseHost(new DbContextOptionsBuilder(), connection)
        .UseScimStore("Member_")
        .Options;
}
