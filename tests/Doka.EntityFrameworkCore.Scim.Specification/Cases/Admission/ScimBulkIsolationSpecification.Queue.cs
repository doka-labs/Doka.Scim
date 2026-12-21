namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBulkIsolationSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_OverlappingRenamesOfTwoUsersInOneInventory_RenameBoth(
        int databaseLevel,
        int efLevel,
        bool fenced
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        // WHY: The built-in pair proof is qualified only on these engines; PostgreSQL ends one of two overlapping
        // writes to one inventory, and SQL Server is not qualified, so there every Bulk request runs in order.
        Assert.SkipUnless(
            database.Engine is "sqlite" or "mariadb" or "mysql",
            "Pairs are qualified on SQLite, MariaDB and MySQL only.");

        var gate = new ScimDecisionGate();
        var hold = new ScimCommandHold(
            command => ScimDecisionGate.IsStatement(command, "UPDATE", "ScimResources"),
            gate,
            ScimDecisionGate.HasLockingReads(database));

        await using var bench = await Bench.StartAsync(database, null, cancellationToken, hold);
        if (fenced)
        {
            await Bench
                .Writer(bench.Original)
                .EnsurePolicyFenceAsync(PairScope, cancellationToken);
        }

        hold.Start();
        var first = bench.RenameAsync(bench.First, 0, cancellationToken);
        await hold.Holding.WaitAsync(cancellationToken);

        // Act
        // WHY: The pair approval relies on two renames of different users never failing because of each other: they
        // write disjoint rows, and an existing fence row lets the second wait for the first. The first is held at its
        // write until the second has finished or waits.
        var second = bench.RenameAsync(bench.Second, 1, cancellationToken);
        await ScimLockWait.BlockedOrDoneAsync(
            bench.Original.ServiceProvider.GetRequiredService<Store>(),
            second,
            cancellationToken);

        gate.Reach();
        var errors = new[] { await Record.ExceptionAsync(() => first), await Record.ExceptionAsync(() => second) };

        // Assert
        Assert.Equal([null, null], errors);
    }
}
