using System.Transactions;
using Doka.Scim.Protocol.Admission;
using Microsoft.AspNetCore.Http;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimBulkIsolationSpecification<TServer>
{
    private const string ContextTransaction = "context";
    private const string AmbientTransaction = "ambient";

    [Theory]
    [DatabaseLines(ContextTransaction)]
    [DatabaseLines(AmbientTransaction)]
    public async Task PostBulk_InsideAHostTransaction_Returns500BeforeAnyOperation(
        int databaseLevel,
        int efLevel,
        string transaction
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, "none");
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);
        lab.Gate.HostTransaction = transaction;

        // Act
        var (status, body) = await lab.PostBulkAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        using var refused = body;
        await lab.Gate.HostTransactionCompletion.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal(
            "500",
            refused
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(refused.RootElement.TryGetProperty("scimType", out _));
        Assert.StartsWith(
            "A Bulk request cannot run inside a host transaction. ",
            refused
                .RootElement
                .GetProperty("detail")
                .GetString(),
            StringComparison.Ordinal);

        Assert.False(refused.RootElement.TryGetProperty("Operations", out _));
        Assert.Equal((1, 0), (lab.Gate.HostTransactionsCompleted, lab.Gate.LockRequests));
        Assert.Empty(lab.Gate.Events);
    }

    [Theory]
    [DatabaseLines(ContextTransaction)]
    [DatabaseLines(AmbientTransaction)]
    public async Task PostBulk_InsideAHostTransaction_LeavesTheUsersAndTheJournalUntouched(
        int databaseLevel,
        int efLevel,
        string transaction
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, "none");
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);
        lab.Gate.HostTransaction = transaction;

        // Act
        var (_, body) = await lab.PostBulkAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        body.Dispose();
        await lab.Gate.HostTransactionCompletion.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(
            2,
            await lab.ReadAsync(db => db
                .Set<ScimJournalEntry>()
                .CountAsync(TestContext.Current.CancellationToken)));

        await AssertStoredAsync(lab, ids, [null, null], [1, 1]);
    }

    [Theory]
    [DatabaseLines(ContextTransaction)]
    [DatabaseLines(AmbientTransaction)]
    public async Task PostBulk_AfterTheRefusedHostTransaction_RenamesBoth(
        int databaseLevel,
        int efLevel,
        string transaction
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, "none");
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);
        lab.Gate.HostTransaction = transaction;
        var (_, refused) = await lab.PostBulkAsync(ids, Names, TestContext.Current.CancellationToken);
        refused.Dispose();
        await lab.Gate.HostTransactionCompletion.WaitAsync(TestContext.Current.CancellationToken);
        lab.Gate.HostTransaction = null;

        // Act
        using var accepted = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        AssertBothRenamed(accepted, ids);
        await AssertStoredAsync(lab, ids, Names, Renamed);
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    public async Task PostBulk_RefusedCommitUnderDurableDelivery_FailsOnlyTheRefusedOperation(
        int databaseLevel,
        int efLevel,
        int rejected
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, DurableDelivery);
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);
        lab.Gate.RefusedCommit = ids[rejected];

        // Act
        using var result = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        var rows = result.RootElement.GetProperty("Operations");
        Assert.Equal(2, rows.GetArrayLength());
        AssertUnconfirmed(rows[rejected]);
        Assert.Equal(
            "200",
            rows[1 - rejected]
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    public async Task PostBulk_RefusedCommitUnderDurableDelivery_RollsBackTheRenameItsJournalEntryAndItsMessage(
        int databaseLevel,
        int efLevel,
        int rejected
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel, DurableDelivery);
        var ids = await lab.CreateUsersAsync(TestContext.Current.CancellationToken);
        lab.Gate.RefusedCommit = ids[rejected];

        // Act
        using var result = await lab.PatchBothAsync(ids, Names, TestContext.Current.CancellationToken);

        // Assert
        string?[] names = [Names[0], Names[1]];
        names[rejected] = null;
        long[] revisions = [2, 2];
        revisions[rejected] = 1;
        await AssertStoredAsync(lab, ids, names, revisions);
        var expected = new[] { ids[0] + "#1", ids[1] + "#1", ids[1 - rejected] + "#2" }
            .Order(StringComparer.Ordinal)
            .ToArray();

        var messages = await lab.ReadAsync(db => db
            .Set<ScimDeliveryMessage>()
            .Select(row => row.ResourceId + "#" + row.Sequence)
            .ToArrayAsync(TestContext.Current.CancellationToken));

        var journal = await lab.ReadAsync(db => db
            .Set<ScimJournalEntry>()
            .Select(row => row.ResourceId + "#" + row.Revision)
            .ToArrayAsync(TestContext.Current.CancellationToken));

        Assert.Equal(
            expected,
            messages
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.Equal(
            expected,
            journal
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.Equal((0, 0), (lab.Gate.Met, lab.Receiver.Calls));
    }

    [Theory]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    [DatabaseLines(3)]
    public async Task PostBulk_IndependentRenamesUnderSharedAdmission_RenameBothAndReleaseEveryPermit(
        int databaseLevel,
        int efLevel,
        int capacity
    )
    {
        // Arrange
        await using var admitted = await AdmittedLab.StartAsync(this, databaseLevel, efLevel, capacity);

        // Act
        using var result = await admitted.Lab.PatchBothAsync(
            admitted.Ids,
            Names,
            TestContext.Current.CancellationToken);

        // Assert
        AssertBothRenamed(result, admitted.Ids);
        Assert.Empty(await admitted.Lab.Admission.GetOutstandingAsync(TestContext.Current.CancellationToken));
        await AssertStoredAsync(admitted.Lab, admitted.Ids, Names, Renamed);
    }

    [Theory]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    [DatabaseLines(3)]
    public async Task PostBulk_IndependentRenamesUnderSharedAdmission_HoldOnlyRequestPermitsOfOneOwnerWithinTheCapacity(
        int databaseLevel,
        int efLevel,
        int capacity
    )
    {
        // Arrange
        await using var admitted = await AdmittedLab.StartAsync(this, databaseLevel, efLevel, capacity);

        // Act
        using var result = await admitted.Lab.PatchBothAsync(
            admitted.Ids,
            Names,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.All(admitted.Observed, permits => Assert.InRange(permits.Length, 1, capacity));
        Assert.All(
            admitted.Observed.SelectMany(permits => permits),
            permit => Assert.Equal(ScimAdmissionUse.Request, permit.Use));

        Assert.Single(
            admitted
                .Observed
                .Take(2)
                .SelectMany(permits => permits)
                .Select(permit => permit.Owner)
                .Distinct());
    }

    [Theory]
    [DatabaseLines(1, 1)]
    [DatabaseLines(2, 2)]
    [DatabaseLines(3, 2)]
    public async Task PostBulk_IndependentRenamesUnderSharedAdmission_HoldTwoPermitsOnlyWhenTwoAreFreeAndWritersQueue(
        int databaseLevel,
        int efLevel,
        int capacity,
        int held
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(
            databaseLevel,
            efLevel,
            TestContext.Current.CancellationToken);

        await using var admitted = await AdmittedLab.StartAsync(database, capacity);
        var expected = ExpectedPermits(database, held);

        // Act
        using var result = await admitted.Lab.PatchBothAsync(
            admitted.Ids,
            Names,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected.Events, admitted.Lab.Gate.Events.Take(4));
        Assert.Equal(expected.Met, admitted.Lab.Gate.Met);
        Assert.All(admitted.Observed.Take(2), permits => Assert.Equal(expected.Held, permits.Length));
    }

    /// <summary>
    /// Gets how many permits two independent renames hold together: both renames meet only where the engine queues
    /// writers and two permits are free; otherwise they run one after the other with one permit.
    /// </summary>
    private static (int Held, int Met, string[] Events) ExpectedPermits(
        ScimTestDatabase database,
        int held
    )
    {
        var together = QueuesInventoryWriters(database)
            ? held
            : 1;

        return together == 2
            ? (2, 2, PairOrder)
            : (together, 0, SerialOrder);
    }

    /// <summary>
    /// A Bulk lab under shared admission with the given capacity and two users; it records the outstanding permits
    /// each time a rename is authorized.
    /// </summary>
    private sealed class AdmittedLab : IAsyncDisposable
    {
        private AdmittedLab(
            Lab lab,
            string[] ids
        )
        {
            Lab = lab;
            Ids = ids;
        }

        internal Lab Lab { get; }

        internal string[] Ids { get; }

        internal ConcurrentQueue<ScimOutstandingPermit[]> Observed { get; } = new();

        public ValueTask DisposeAsync() => Lab.DisposeAsync();

        internal static async Task<AdmittedLab> StartAsync(
            ScimBulkIsolationSpecification<TServer> owner,
            int databaseLevel,
            int efLevel,
            int capacity
        )
        {
            var database = await owner.Server.CreateAsync(
                databaseLevel,
                efLevel,
                TestContext.Current.CancellationToken);

            var admitted = await StartAsync(database, capacity);
            admitted.Lab.Owned.Add(database);

            return admitted;
        }

        internal static async Task<AdmittedLab> StartAsync(
            ScimTestDatabase database,
            int capacity
        )
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var lab = await Lab.StartAsync(database, "none", true, cancellationToken);
            await lab.Admission.ConfigureAsync(new ScimAdmissionOptions { Capacity = capacity }, cancellationToken);
            var admitted = new AdmittedLab(lab, await lab.CreateUsersAsync(cancellationToken));
            lab.Gate.WhenAuthorized = async ()
                => admitted.Observed.Enqueue(await lab.Admission.GetOutstandingAsync(cancellationToken));

            return admitted;
        }
    }

    // WHY: The host wraps the request in a transaction of its own, on the context of the request or as an ambient
    // transaction, and completes it after the endpoint returned.
    private static class HostTransactions
    {
        internal static async Task RunAsync(
            HttpContext http,
            Gate gate,
            RequestDelegate next
        )
        {
            if (gate.HostTransaction == AmbientTransaction)
            {
                using var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
                await next(http);
                scope.Complete();
                gate.CompleteHostTransaction();
            }
            else if (gate.HostTransaction == ContextTransaction)
            {
                var db = http.RequestServices.GetRequiredService<Store>();
                await using var transaction = await db.Database.BeginTransactionAsync(http.RequestAborted);
                await next(http);
                await transaction.CommitAsync(http.RequestAborted);
                gate.CompleteHostTransaction();
            }
            else
            {
                await next(http);
            }
        }
    }
}
