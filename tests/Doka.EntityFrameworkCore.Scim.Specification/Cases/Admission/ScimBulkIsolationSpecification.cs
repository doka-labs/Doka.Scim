namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBulkIsolationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimBulkIsolationSpecification(
        TServer server
    ) : base(server) { }

    private static string[] PairOrder => [Authorized, Authorized, Committed, Committed];
    private static string[] SerialOrder => [Authorized, Committed, Authorized, Committed];
    private static string[] Names => ["first", "second"];
    private static long[] Renamed => [2, 2];

    [Theory]
    [DatabaseLines]
    public async Task PostBulk_IndependentRenamesWithoutAnIntegration_RenameBothInTwoUnitsUnderOneLock(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, "none");
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);

        // Act
        using var result = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        AssertBothRenamed(result, ids);
        Assert.Equal(1, lab.Gate.LockRequests);
        Assert.Equal(
            2,
            lab
                .Gate
                .CommitContexts
                .Distinct()
                .Count());

        await AssertStoredAsync(lab, ids, Names, Renamed);
        Assert.Empty(await lab.ReadAsync(db => db.Effects.ToArrayAsync(TestContext.Current.CancellationToken)));
        Assert.Empty(
            await lab.ReadAsync(db => db
                .Set<ScimDeliveryMessage>()
                .ToArrayAsync(TestContext.Current.CancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task PostBulk_IndependentRenamesWithoutAnIntegration_OverlapOnlyOnEnginesThatQueueWriters(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var lab = await Lab.StartAsync(database, "none", TestContext.Current.CancellationToken);
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);
        var expected = ExpectedPairing(database);

        // Act
        using var result = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected.Met, lab.Gate.Met);
        Assert.Equal(expected.Events, lab.Gate.Events.Take(4));
    }

    [Theory]
    [DatabaseLines(SameContext)]
    [DatabaseLines(SharedTransaction)]
    [DatabaseLines(DurableDelivery)]
    public async Task PostBulk_IndependentRenamesWithAnIntegration_RunOneUnitAfterTheOther(
        int databaseLevel,
        int efLevel,
        string integration
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, integration);
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);

        // Act
        using var result = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        AssertBothRenamed(result, ids);
        Assert.Equal((1, 0), (lab.Gate.LockRequests, lab.Gate.Met));
        Assert.Equal(SerialOrder, lab.Gate.Events.Take(4));
        Assert.Equal(
            2,
            lab
                .Gate
                .CommitContexts
                .Distinct()
                .Count());

        await AssertStoredAsync(lab, ids, Names, Renamed);
    }

    [Theory]
    [DatabaseLines(SameContext)]
    [DatabaseLines(SharedTransaction)]
    public async Task PostBulk_IndependentRenamesWithATransactionalIntegration_StageEachEffectInItsWriteUnit(
        int databaseLevel,
        int efLevel,
        string integration
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, integration);
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);

        // Act
        using var result = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([true, true], lab.Gate.StagedInTheWriteUnit);
        Assert.Equal([ids[0] + "=first", ids[1] + "=second"], await ReadEffectsAsync(lab));
        Assert.Empty(
            await lab.ReadAsync(db => db
                .Set<ScimDeliveryMessage>()
                .ToArrayAsync(TestContext.Current.CancellationToken)));
    }

    [Theory]
    [DatabaseLines]
    public async Task PostBulk_IndependentRenamesWithTheSameContextIntegration_StageInTheCommittingContexts(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, SameContext);
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);

        // Act
        using var result = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(lab.Gate.CommitContexts, lab.Gate.StagingContexts);
    }

    [Theory]
    [DatabaseLines]
    public async Task PostBulk_IndependentRenamesWithDurableDelivery_OnlyEnqueueOneMessagePerRename(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, DurableDelivery);
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);

        // Act
        using var result = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        var messages = await lab.ReadAsync(db => db
            .Set<ScimDeliveryMessage>()
            .Select(row => row.ResourceId + "#" + row.Sequence)
            .ToArrayAsync(TestContext.Current.CancellationToken));

        // WHY: Each resource has its own stream: the first message stems from the create, the second from the rename.
        Assert.Equal(
            ids
                .SelectMany(id => new[] { id + "#1", id + "#2" })
                .Order(StringComparer.Ordinal),
            messages.Order(StringComparer.Ordinal));

        Assert.Equal(0, lab.Receiver.Calls);
        Assert.Empty(await lab.ReadAsync(db => db.Effects.ToArrayAsync(TestContext.Current.CancellationToken)));
    }

    [Theory]
    [DatabaseLines(SameContext, 0)]
    [DatabaseLines(SameContext, 1)]
    [DatabaseLines(SharedTransaction, 0)]
    [DatabaseLines(SharedTransaction, 1)]
    public async Task PostBulk_RenameWhoseApplicationEffectIsRejected_FailsOnlyItsOwnOperation(
        int databaseLevel,
        int efLevel,
        string integration,
        int rejected
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, integration);
        var (ids, names) = await ArrangeTakenLabelAsync(lab, rejected);

        // Act
        using var result = await lab.PatchBothAsync(ids, names, TestContext.Current.CancellationToken);

        // Assert
        var rows = result.RootElement.GetProperty("Operations");
        Assert.Equal(2, rows.GetArrayLength());
        AssertUnconfirmed(rows[rejected]);
        Assert.Equal(
            "500",
            rows[rejected]
                .GetProperty("response")
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "200",
            rows[1 - rejected]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            ids[1 - rejected],
            rows[1 - rejected]
                .GetProperty("response")
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [DatabaseLines(SameContext, 0, Authorized, Authorized, Committed)]
    [DatabaseLines(SameContext, 1, Authorized, Committed, Authorized)]
    [DatabaseLines(SharedTransaction, 0, Authorized, Authorized, Committed)]
    [DatabaseLines(SharedTransaction, 1, Authorized, Committed, Authorized)]
    public async Task PostBulk_RenameWhoseApplicationEffectIsRejected_RollsBackOnlyItsOwnRename(
        int databaseLevel,
        int efLevel,
        string integration,
        int rejected,
        string firstEvent,
        string secondEvent,
        string thirdEvent
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, integration);
        var (ids, names) = await ArrangeTakenLabelAsync(lab, rejected);

        // Act
        using var result = await lab.PatchBothAsync(ids, names, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, lab.Gate.Met);
        Assert.Equal([firstEvent, secondEvent, thirdEvent], lab.Gate.Events.Take(3));
        names[rejected] = null;
        long[] revisions = [2, 2];
        revisions[rejected] = 1;
        await AssertStoredAsync(lab, ids, names, revisions);
        Assert.Equal(["other=taken", ids[1 - rejected] + "=free"], await ReadEffectsAsync(lab));
        Assert.Equal(
            3,
            await lab.ReadAsync(db => db
                .Set<ScimJournalEntry>()
                .CountAsync(TestContext.Current.CancellationToken)));
    }

    // WHY: Two overlapping units of one inventory wait for each other on SQLite and on MariaDB or MySQL. On the
    // other engines one of them would lose its commit, so the provider keeps such a request in request order there.
    private static bool QueuesInventoryWriters(
        ScimTestDatabase database
    ) => database.ProviderName is "Microsoft.EntityFrameworkCore.Sqlite" or "Doka.EntityFrameworkCore.MySql";

    /// <summary>
    /// Gets how two independent renames meet on the engine of the database: both units authorize before either
    /// commits where the engine queues writers, and run one after the other elsewhere.
    /// </summary>
    private static (int Met, string[] Events) ExpectedPairing(
        ScimTestDatabase database
    ) => QueuesInventoryWriters(database)
        ? (2, PairOrder)
        : (0, SerialOrder);

    private async Task<Lab> StartLabAsync(
        int databaseLevel,
        int efLevel,
        string integration
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, TestContext.Current.CancellationToken);
        try
        {
            var lab = await Lab.StartAsync(database, integration, TestContext.Current.CancellationToken);
            lab.Owned.Add(database);

            return lab;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    /// <summary>Creates both users and an effect that already takes the label the rejected rename asks for.</summary>
    private static async Task<(string[] Ids, string?[] Names)> ArrangeTakenLabelAsync(
        Lab lab,
        int rejected
    )
    {
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);
        await lab.ReadAsync(async db =>
        {
            db.Effects.Add(
                new Effect
                {
                    Subject = "other",
                    Label = "taken",
                });

            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        string?[] names = ["free", "free"];
        names[rejected] = "taken";

        return (ids, names);
    }

    private static Task<string[]> ReadEffectsAsync(
        Lab lab
    ) => lab.ReadAsync(db => db
        .Effects
        .OrderBy(row => row.Id)
        .Select(row => row.Subject + "=" + row.Label)
        .ToArrayAsync(TestContext.Current.CancellationToken));

    private static void AssertUnconfirmed(
        JsonElement row
    )
    {
        Assert.Equal(
            "500",
            row
                .GetProperty("status")
                .GetString());

        var failure = row.GetProperty("response");
        Assert.False(failure.TryGetProperty("scimType", out _));
        Assert.Equal(
            "The bulk resource operation could not be confirmed. Its outcome may be unknown: read the resource before "
            + "repeating the operation.",
            failure
                .GetProperty("detail")
                .GetString());
    }

    private static void AssertBothRenamed(
        JsonDocument result,
        string[] ids
    )
    {
        var rows = result.RootElement.GetProperty("Operations");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.Equal(
            ids.Select((id, index) => ((string?)"200", (string?)(ServiceBase.AbsoluteUri + "/Users/" + id),
                (string?)Names[index])),
            rows
                .EnumerateArray()
                .Select(row => (row
                    .GetProperty("status")
                    .GetString(), row
                    .GetProperty("location")
                    .GetString(), row
                    .GetProperty("response")
                    .GetProperty("displayName")
                    .GetString())));
    }

    private static async Task AssertStoredAsync(
        Lab lab,
        string[] ids,
        string?[] names,
        long[] revisions
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stored = await lab.ReadAsync(db => db
            .Set<ScimResourceRecord>()
            .ToDictionaryAsync(row => row.Id, cancellationToken));

        Assert.Equal(names.Zip(revisions), ids.Select(id => (stored[id].DisplayName, stored[id].Revision)));
    }
}
