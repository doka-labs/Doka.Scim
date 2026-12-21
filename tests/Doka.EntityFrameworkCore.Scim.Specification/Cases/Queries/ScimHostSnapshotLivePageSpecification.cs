namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A page read inside a repeatable-read snapshot of the host while a write renames a counted group;
/// only engines whose snapshot lets the write commit meanwhile register it.
/// </summary>
public abstract class ScimHostSnapshotLivePageSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimHostSnapshotLivePageSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task SearchInHostSnapshot_WriteStartedAfterTheCount_ReturnsTheCountedPageInOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, true, cancellationToken);

        // Act
        var page = await lab.SearchInHostSnapshotAsync();

        // Assert
        Assert.Equal(2, page.TotalResults);
        Assert.Equal(
            [lab.GroupId, lab.UserId],
            page
                .Resources
                .Select(row => row.Id)
                .ToArray());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchInHostSnapshot_WriteStartedAfterTheCount_ReturnsTheDisplaysBeforeTheWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, true, cancellationToken);

        // Act
        var page = await lab.SearchInHostSnapshotAsync();

        // Assert
        var original = Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false);
        Assert.Equal(
            "Alpha",
            original[0]
                .Resource
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            "Alpha",
            original[1]
                .Resource
                .GetProperty("groups")[0]
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchInHostSnapshot_AfterTheConcurrentWrite_FindsOnlyTheUserWithTheNewDisplay(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, true, cancellationToken);
        var original = Assert
            .IsType<IReadOnlyList<ScimResourceSnapshot>>(
                (await lab.SearchInHostSnapshotAsync()).Snapshots,
                exactMatch: false)[1];

        await lab.WaitForWriteAsync();

        // Act
        var fresh = await lab.SearchAsync();

        // Assert
        Assert.Equal(1, fresh.TotalResults);
        Assert.Equal(
            lab.UserId,
            Assert.Single(fresh.Resources)
                .Id);

        var changed = Assert.Single(
            Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(fresh.Snapshots, exactMatch: false));

        Assert.Equal(
            "Zulu",
            changed
                .Resource
                .GetProperty("groups")[0]
                .GetProperty("display")
                .GetString());

        Assert.True(changed.Revision > original.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchInHostSnapshot_AfterTheConcurrentWrite_LeavesNoTransactionOpen(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, true, cancellationToken);
        await lab.SearchInHostSnapshotAsync();
        await lab.WaitForWriteAsync();

        // Act
        await lab.SearchAsync();

        // Assert
        Assert.Null(lab.Reader.CurrentTransaction);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchInHostSnapshot_WriteStartedAfterTheCount_CommitsTheWriteBeforeThePageReturns(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, true, cancellationToken);

        // Act
        await lab.SearchInHostSnapshotAsync();

        // Assert
        Assert.True(lab.Observer.Write?.IsCompletedSuccessfully);
        Assert.True(lab.TransactionStart.Started.Task.IsCompletedSuccessfully);
    }
}
