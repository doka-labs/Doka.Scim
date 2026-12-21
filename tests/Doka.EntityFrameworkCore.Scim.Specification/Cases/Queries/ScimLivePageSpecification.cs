namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A page the provider reads in its own snapshot while a write renames a counted group.
/// </summary>
public abstract class ScimLivePageSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimLivePageSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_WriteStartedAfterTheCount_ReturnsTheCountedPageInOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, false, cancellationToken);

        // Act
        var page = await lab.SearchAsync();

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
    public async Task SearchAsync_WriteStartedAfterTheCount_ReturnsTheDisplaysBeforeTheWrite(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, false, cancellationToken);

        // Act
        var page = await lab.SearchAsync();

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
    public async Task SearchAsync_AfterTheConcurrentWrite_FindsOnlyTheUserWithTheNewDisplay(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, false, cancellationToken);
        var original = Assert
            .IsType<IReadOnlyList<ScimResourceSnapshot>>((await lab.SearchAsync()).Snapshots, exactMatch: false)[1];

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
    public async Task SearchAsync_AfterTheConcurrentWrite_LeavesNoTransactionOpen(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, false, cancellationToken);
        await lab.SearchAsync();
        await lab.WaitForWriteAsync();

        // Act
        await lab.SearchAsync();

        // Assert
        Assert.Null(lab.Reader.CurrentTransaction);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_WriteStartedAfterTheCount_StartsTheWriteTransactionDuringTheSearch(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimLivePageLab.StartAsync(database, false, cancellationToken);

        // Act
        await lab.SearchAsync();

        // Assert
        Assert.NotNull(lab.Observer.Write);
        Assert.True(lab.TransactionStart.Started.Task.IsCompletedSuccessfully);
    }
}
