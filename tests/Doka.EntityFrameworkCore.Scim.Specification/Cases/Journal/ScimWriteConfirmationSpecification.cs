namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimWriteConfirmationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimWriteConfirmationSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_FirstConditionalWrite_Returns200(
        int databaseLevel,
        int efLevel,
        bool withSelector
    )
    {
        // Arrange
        await using var host = await ConfirmationHost.StartAsync(Server, databaseLevel, efLevel, withSelector);

        // Act
        using var response = await host.PatchAsync("first");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ReplayWithTheFieldNowReadOnly_Returns200WithoutAJournalEntry(
        int databaseLevel,
        int efLevel,
        bool withSelector
    )
    {
        // Arrange
        await using var host = await ConfirmationHost.StartAsync(Server, databaseLevel, efLevel, withSelector);
        await host.ArrangeAsync(ConfirmationStage.FirstWritten);
        host.Access.DenyDisplayName = true;

        // Act
        using var response = await host.PatchAsync("first");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, await host.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ReplayOfTheConfirmedWrite_Returns200WithItsETagWithoutAJournalEntry(
        int databaseLevel,
        int efLevel,
        bool withSelector
    )
    {
        // Arrange
        await using var host = await ConfirmationHost.StartAsync(Server, databaseLevel, efLevel, withSelector);
        await host.ArrangeAsync(ConfirmationStage.DeniedReplay);
        host.Access.DenyDisplayName = false;

        // Act
        using var response = await host.PatchAsync("first");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(host.FirstTag, response.Headers.ETag);
        Assert.Equal(2, await host.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines(false, "old")]
    [DatabaseLines(true, "first")]
    public async Task GetAsync_AfterEveryReplay_KeepsTheConfirmedETagTheTagsAndTheJournal(
        int databaseLevel,
        int efLevel,
        bool withSelector,
        string firstTag
    )
    {
        // Arrange
        await using var host = await ConfirmationHost.StartAsync(Server, databaseLevel, efLevel, withSelector);
        await host.ArrangeAsync(ConfirmationStage.Replayed);

        // Act
        using var current = await host.Client.GetAsync(host.Target, TestCancellationToken);

        // Assert
        Assert.Equal(host.FirstTag, current.Headers.ETag);
        using var state = JsonDocument.Parse(await current.Content.ReadAsByteArrayAsync(TestCancellationToken));
        var tags = state
            .RootElement
            .GetProperty(ScimWriteConfirmationValues.TagSchema)
            .GetProperty("tags");

        Assert.Equal(
            (firstTag, "keep"),
            (tags[0]
                .GetString(), tags[1]
                .GetString()));

        Assert.Equal(2, await host.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_UnconditionalWriteOfAnotherName_Returns200(
        int databaseLevel,
        int efLevel,
        bool withSelector
    )
    {
        // Arrange
        await using var host = await ConfirmationHost.StartAsync(Server, databaseLevel, efLevel, withSelector);
        await host.ArrangeAsync(ConfirmationStage.Replayed);

        // Act
        using var response = await host.PatchAsync("later", conditional: false);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_ReplayAfterAnotherWrite_Returns412WithOnlyTheOtherJournalEntry(
        int databaseLevel,
        int efLevel,
        bool withSelector
    )
    {
        // Arrange
        await using var host = await ConfirmationHost.StartAsync(Server, databaseLevel, efLevel, withSelector);
        await host.ArrangeAsync(ConfirmationStage.OtherWritten);

        // Act
        using var response = await host.PatchAsync("first");

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(3, await host.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines(false)]
    public async Task PatchAsync_RemoveWithoutEffectUnderAStaleTag_Returns412WithoutAJournalEntry(
        int databaseLevel,
        int efLevel,
        bool withSelector
    )
    {
        // Arrange
        await using var host = await ConfirmationHost.StartAsync(Server, databaseLevel, efLevel, withSelector);
        await host.ArrangeAsync(ConfirmationStage.FirstWritten);

        // Act
        using var response = await host.RemoveAbsentNickNameAsync();
        using var current = await host.Client.GetAsync(host.Target, TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(host.FirstTag, current.Headers.ETag);
        Assert.Equal(2, await host.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines(false)]
    public async Task PatchAsync_RemoveWithoutEffectUnderTheCurrentTag_Returns200AndKeepsTheTag(
        int databaseLevel,
        int efLevel,
        bool withSelector
    )
    {
        // Arrange
        await using var host = await ConfirmationHost.StartAsync(Server, databaseLevel, efLevel, withSelector);

        // Act
        using var response = await host.RemoveAbsentNickNameAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(host.CreationTag, response.Headers.ETag);
        Assert.Equal(1, await host.CountJournalAsync());
    }

    private enum ConfirmationStage
    {
        Created,
        FirstWritten,
        DeniedReplay,
        Replayed,
        OtherWritten,
    }
}
