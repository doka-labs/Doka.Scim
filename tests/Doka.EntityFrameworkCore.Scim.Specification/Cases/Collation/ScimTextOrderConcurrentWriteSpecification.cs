namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>First writers of a database that overlap while no text order is recorded yet.</summary>
public abstract class ScimTextOrderConcurrentWriteSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimConcurrentWriteServer
{
    protected ScimTextOrderConcurrentWriteSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_TwoFirstWritersOfTheCollationOrder_StoresBothResources(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, cancellationToken);
        var starts = new ScimConcurrentStarts();
        var first = lab.Open(ScimTextOrder.UnicodeCollation, starts);
        var second = lab.Open(ScimTextOrder.UnicodeCollation, starts);

        // Act
        await Task.WhenAll(
            first.CreateRepeatedlyAsync("a", cancellationToken),
            second.CreateRepeatedlyAsync("b", cancellationToken));

        // Assert
        var stored = await first
            .Db
            .Set<ScimResourceRecord>()
            .CountAsync(cancellationToken);

        Assert.Equal(2, stored);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_TwoFirstWritersOfDifferentOrders_StoresTheKeysOfOneOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, cancellationToken);
        var starts = new ScimConcurrentStarts();
        var first = lab.Open(ScimTextOrder.UnicodeCollation, starts);
        var second = lab.Open(ScimTextOrder.CodePoint, starts);

        // Act
        var failures = await Task.WhenAll(
            TryCreateAsync(first, "a", cancellationToken),
            TryCreateAsync(second, "b", cancellationToken));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(
            Assert.Single(failures, failure => failure is not null),
            exactMatch: false);

        Assert.Equal(503, error.Status);
        var stored = await first
            .Db
            .Set<ScimResourceRecord>()
            .CountAsync(cancellationToken);

        Assert.Equal(1, stored);
    }

    // WHY: Either side may win or fail with 503. The second rebuild completes a failed one and changes nothing after a
    // successful one, so a key the race left in the previous order stays visible.
    [Theory]
    [DatabaseLines]
    public async Task RebuildTextOrderAsync_OverlappingWriterOfThePreviousOrder_LeavesNoKeyOfThatOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, cancellationToken);
        await lab
            .Open(ScimTextOrder.CodePoint)
            .CreateLabelAsync("A", cancellationToken);

        var starts = new ScimConcurrentStarts();
        var writer = lab.Open(ScimTextOrder.CodePoint, starts);
        var host = lab.Open(ScimTextOrder.UnicodeCollation, starts);

        // Act
        var failures = await Task.WhenAll(
            TryCreateAsync(writer, "B", cancellationToken),
            TryRebuildAsync(host, cancellationToken));

        await host.RebuildAsync(cancellationToken);

        // Assert
        Assert.All(
            failures.OfType<Exception>(),
            failure => Assert.Equal(503, Assert.IsType<ScimProtocolException>(failure, exactMatch: false).Status));

        await host.AssertIdKeysAsync(ScimTextOrder.UnicodeCollation, cancellationToken);
    }

    private static async Task<Exception?> TryRebuildAsync(
        ScimTextOrderLab.Host host,
        CancellationToken cancellationToken
    ) => await Record.ExceptionAsync(() => host.RebuildAsync(cancellationToken));

    private static async Task<Exception?> TryCreateAsync(
        ScimTextOrderLab.Host host,
        string code,
        CancellationToken cancellationToken
    ) => await Record.ExceptionAsync(() => host.CreateRepeatedlyAsync(code, cancellationToken));
}
