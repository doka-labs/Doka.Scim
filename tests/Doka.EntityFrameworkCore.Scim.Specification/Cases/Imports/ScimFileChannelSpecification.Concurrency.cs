using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Concurrent and cancelled runs: two runs that create one key store one User, and a cancelled run keeps what it
/// wrote and stops before the next record.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_TwoRunsCreatingOneKeyAtOnce_StoreOneUserAndReplaceIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var arrivals = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // WHY: Both runs found no User for the key; the gate holds the first creation until the second has also
        // passed its key search, so both creations run at once.
        lab.BeforeAccess = (operation, token) =>
        {
            if (operation != ScimProvisioningOperation.Create)
            {
                return Task.CompletedTask;
            }

            if (Interlocked.Increment(ref arrivals) == 2)
            {
                both.TrySetResult();
            }

            return both.Task.WaitAsync(token);
        };

        // Act
        var reports = await Task.WhenAll(
            RunAsync(lab, Snapshot([User(1, "1001", "anna")]), ScimSourceSyncMode.Changes, cancellationToken),
            RunAsync(lab, Snapshot([User(1, "1001", "anne")]), ScimSourceSyncMode.Changes, cancellationToken));

        // Assert
        var stored = Assert.Single(await ReadAsync(lab, null, cancellationToken));
        Assert.Equal("1001", stored.ExternalId);
        Assert.Equal(
            [ScimSourceSyncOutcome.Created, ScimSourceSyncOutcome.Updated],
            reports
                .Select(report => Assert.Single(report.Results)
                    .Outcome)
                .Order()
                .ToArray());

        Assert.All(reports, report => Assert.Equal(stored.ResourceId, report.Results[0].ResourceId));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CancelledAfterTheFirstRecord_KeepsItsWriteAndStopsBeforeTheNext(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // WHY: Each creation authorizes the channel identity twice, so the third authorization starts the second.
        lab.StopAtCreation = 3;

        // Act
        var error = await Record.ExceptionAsync(() => RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben"), User(3, "1003", "cleo")]),
            ScimSourceSyncMode.Complete,
            cancellationToken));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Equal(["1001"], (await ReadAsync(lab, null, cancellationToken)).Select(row => row.ExternalId));
    }
}
