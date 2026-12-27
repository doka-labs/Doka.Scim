using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Writers that decide on the same key in transactions that overlap: the result is one that some order of the writers
/// would have produced as well.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    /// <remarks>
    /// The creation has read that nobody has the key. Another run then creates the key, and a SCIM change of that user
    /// releases the claim, so the claim alone would no longer stop the first creation.
    /// </remarks>
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_KeyCreatedAndItsClaimReleasedWhileACreationRuns_StoresOneUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var gate = new ScimDecisionGate();
        var hold = HoldCreation(gate);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, hold);
        await ArrangeInventoryAsync(lab, cancellationToken);
        await using var observing = lab.CreateScope();
        var observer = observing.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        hold.Start();

        // Act
        var held = CreateAsync("anna");
        await Task.WhenAny(hold.Holding, held);
        Assert.True(hold.Holding.IsCompleted);

        // WHY: The SQLite provider waits for the writer slot on the calling thread, which has to release the hold.
        var other = Task.Run(() => CreateAsync("anne"), cancellationToken);
        await ScimLockWait.BlockedOrDoneAsync(observer, other, cancellationToken);
        if (other.IsCompleted)
        {
            await lab.ReplaceUserAsync(Id(await other, 1), ScimUser("anne", "1001", "Engineer"), cancellationToken);
        }

        gate.Reach();
        var reports = await Task.WhenAll(held, other);

        // Assert
        Assert.Single(await ReadAsync(lab, null, cancellationToken), row => row.ExternalId == "1001");
        Assert.Equal(
            [ScimSourceSyncOutcome.Created, ScimSourceSyncOutcome.Updated],
            reports
                .Select(report => Assert.Single(Rows(report)))
                .Select(row => row.Outcome)
                .Order()
                .ToArray());

        Task<ScimSourceSyncReport> CreateAsync(
            string name
        ) => RunAsync(

            // WHY: The test awaits both runs before it disposes the lab.
            // ReSharper disable once AccessToDisposedClosure
            lab,
            Snapshot([User(1, "1001", name)]),
            ScimSourceSyncMode.Changes,
            cancellationToken);
    }

    /// <remarks>
    /// The creation has read that nobody has the key, a SCIM client then stores the key, and the third writer resolves
    /// that user. Had the creation come first, the third writer would have found two users.
    /// </remarks>
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task RunAsync_KeyResolvedWhileACreationOfTheKeyRuns_WritesNoAmbiguousKey(
        int databaseLevel,
        int efLevel,
        bool group
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var gate = new ScimDecisionGate();
        var hold = HoldCreation(gate);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, hold);
        await ArrangeInventoryAsync(lab, cancellationToken);
        await using var observing = lab.CreateScope();
        var observer = observing.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        hold.Start();

        // Act
        var held = RunAsync(lab, Snapshot([User(1, "1001", "anna")]), ScimSourceSyncMode.Changes, cancellationToken);

        await Task.WhenAny(hold.Holding, held);
        Assert.True(hold.Holding.IsCompleted);

        // WHY: The SQLite provider waits for the writer slot on the calling thread, which has to release the hold.
        var client = Task.Run(

            // WHY: The test awaits the client before it disposes the lab.
            // ReSharper disable once AccessToDisposedClosure
            () => lab.CreateUserAsync(ScimUser("anne", "1001", null), cancellationToken),
            cancellationToken);

        await ScimLockWait.BlockedOrDoneAsync(observer, client, cancellationToken);
        var clientCameFirst = client.IsCompletedSuccessfully;
        var resolving = Task.Run(ResolveAsync, cancellationToken);
        await ScimLockWait.BlockedOrDoneAsync(observer, resolving, cancellationToken);
        gate.Reach();
        await Task.WhenAll(held, client);
        var outcome = await resolving;

        // Assert
        var stored = await ReadAsync(lab, ScimFileLab.UserType, cancellationToken);
        var users = stored.Count(row => row.ExternalId == "1001");
        Assert.False(
            clientCameFirst && users == 2 && outcome is ScimSourceSyncOutcome.Updated or ScimSourceSyncOutcome.Created,
            $"{outcome} with {users} users");

        if (ScimDecisionGate.HasLockingReads(database))
        {
            Assert.Equal((2, ScimSourceSyncOutcome.AmbiguousTarget), (users, outcome));
        }

        async Task<ScimSourceSyncOutcome?> ResolveAsync()
        {
            try
            {
                // WHY: The test awaits this writer before it disposes the lab.
                var report = group
                    ? await RunAsync(

                        // ReSharper disable once AccessToDisposedClosure
                        lab,
                        Snapshot([], [Group(1, "staff", "Staff", "1001")]),
                        ScimSourceSyncMode.Changes,
                        cancellationToken)

                    // ReSharper disable once AccessToDisposedClosure
                    : await lab.RunAsync(
                        Extra(),
                        Snapshot([Extra(1, "1001", "de-DE", "C-1")]),
                        ScimSourceSyncMode.Changes,
                        cancellationToken);

                return Assert.Single(Rows(report))
                    .Outcome;
            }
            catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.ServiceUnavailable)
            {
                // WHY: A serializable engine may end this writer instead of the creation; nothing was written.
                return null;
            }
        }
    }

    /// <summary>Stores a user and a group, so that no writer of the race is the first of its resource type.</summary>
    private static Task<ScimSourceSyncReport> ArrangeInventoryAsync(
        ScimFileLab lab,
        CancellationToken cancellationToken
    ) => RunAsync(
        lab,
        Snapshot([User(1, "9000", "zoe")], [Group(1, "first", "First", "9000")]),
        ScimSourceSyncMode.Changes,
        cancellationToken);

    /// <summary>Holds the first run right before it stores the user it creates.</summary>
    private static ScimCommandHold HoldCreation(
        ScimDecisionGate gate
    ) => new(
        command => ScimDecisionGate.IsStatement(command, "INSERT", "ScimAttributeClaims")
            || ScimDecisionGate.IsStatement(command, "INSERT", "ScimResources"),
        gate,
        lockingReads: true);
}
