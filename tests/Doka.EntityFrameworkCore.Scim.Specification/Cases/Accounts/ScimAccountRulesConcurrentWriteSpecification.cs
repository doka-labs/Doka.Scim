using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Account projections against other writers of the same database.</summary>
public abstract class ScimAccountRulesConcurrentWriteSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimConcurrentWriteServer
{
    protected ScimAccountRulesConcurrentWriteSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope Hr => new("tenant", "hr", "admin");
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ApplyAsync_ApplicationGrantsTheRightDuringItsWithdrawal_KeepsTheLocalGrant(
        int databaseLevel,
        int efLevel,
        bool detached
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var group = await lab.GroupAsync(Hr, "readers");
        var run = await lab.OpenAsync(Policy(1, group));
        var user = await run.UserAsync(Hr, true);
        await run.MembersAsync(Hr, group, user);
        lab.Host.Applying = GrantTheReaderRight(lab);

        // Act
        await (detached
            ? run.DetachAsync(Hr, user)
            : (Task)run.MembersAsync(Hr, group));

        // Assert
        Assert.Empty((await lab.StateAsync()).Rights);
        Assert.Equal("reader", await lab.LocalRightsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task UserAsync_ApplicationLocksTheAccountDuringTheLink_NeverActivatesIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var locks = new List<Task>();
        lab.Host.Applying = LockTheAccountOnce(lab, locks);
        var first = await lab.OpenAsync(Policy(1));

        // Act
        var error = await Record.ExceptionAsync(() => first.UserAsync(Hr, true));
        await Task.WhenAll(locks);

        // Assert
        // WHY: The engine decides whether the link fails, runs again inside the store or stores its change first.
        Assert.False((await lab.StateAsync()).Effective);
        if (error is not null)
        {
            var second = await lab.OpenAsync(Policy(1));
            await second.UserAsync(Hr, true);
        }

        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines(ScimAccountVariant.SameContext)]
    [DatabaseLines(ScimAccountVariant.Durable)]
    public async Task ReconcileAsync_MembershipEndsAtTheSameTime_LeavesNoRight(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel, variant);
        var group = await lab.GroupAsync(Hr, "readers");
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, true);
        await first.MembersAsync(Hr, group, user);
        await first.DeliverAsync();

        // Act
        await RaceAsync(
            () => lab.OpenAsync(Policy(2, group)),
            run => run.ReconcileAsync(),
            run => run.MembersAsync(Hr, group));

        // Assert
        var after = await lab.OpenAsync(Policy(2, group));
        await after.ActivateDeliveryAsync(1);
        await after.DeliverAsync();
        Assert.Equal(new ScimLabState(true, false, ""), await lab.StateAsync());
        Assert.Equal(2, (await after.InspectAsync(Hr, user)).Generation);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_LeaderIsDeactivatedAtTheSameTime_LeavesTheAccountInactive(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1));
        var user = await first.UserAsync(Hr, true);

        // Act
        await RaceAsync(
            () => lab.OpenAsync(Policy(2)),
            run => run.ReconcileAsync(),
            run => run.ReplaceAsync(
                Hr,
                ScimIdentityResourceTypes.User,
                user,
                new JsonObject
                {
                    ["userName"] = "one",
                    ["active"] = false,
                }));

        // Assert
        Assert.False((await lab.StateAsync()).Effective);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileAsync_ProfileValueChangesAtTheSameTime_EndsWithTheLastSourceValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var first = await lab.OpenAsync(Policy(1), Profile(1));
        var user = await first.UserAsync(Hr, true);
        await first.ReplaceAsync(Hr, ScimIdentityResourceTypes.User, user, Person("before"));

        // Act
        await RaceAsync(
            () => lab.OpenAsync(Policy(2), Profile(2)),
            run => run.ReconcileAsync(),
            run => run.ReplaceAsync(Hr, ScimIdentityResourceTypes.User, user, Person("after")));

        // Assert
        Assert.Equal(
            "after",
            await lab.ReadAsync(db => db
                .Accounts
                .Select(row => row.Title)
                .SingleAsync(TestCancellationToken)));
    }

    private static JsonObject Person(
        string title
    ) => new()
    {
        ["userName"] = "one",
        ["active"] = true,
        ["title"] = title,
    };

    private static ScimManagedProfile<ScimLabAccount> Profile(
        long generation
    )
    {
        var projection = new ScimProfileMap<ScimLabAccount>(
                ScimIdentityResourceTypes.User,
                "profile",
                generation.ToString(CultureInfo.InvariantCulture))
            .Convert("title", row => row.Title, value => value.GetString())
            .Compile();

        return new ScimManagedProfile<ScimLabAccount>(
            "tenant",
            "app",
            generation,
            projection,
            [new ScimProfileOwner(nameof(ScimLabAccount.Title), ["hr"])]);
    }

    /// <summary>
    ///     Runs both steps on two servers at once. A step that lost against the other one runs again, as its caller
    ///     would do it.
    /// </summary>
    private static async Task RaceAsync(
        Func<Task<ScimAccountLabRun>> open,
        params Func<ScimAccountLabRun, Task>[] steps
    )
    {
        List<ScimAccountLabRun> runs = [];
        foreach (var _ in steps)
        {
            runs.Add(await open());
        }

        var lost = await Task.WhenAll(
            steps
                .Zip(runs)
                .Select(pair => Task.Run(() => Record
                    .ExceptionAsync(() => pair.First(pair.Second))
                    .AsTask()))
                .ToArray());

        for (var index = 0; index < steps.Length; index++)
        {
            if (lost[index] is not null)
            {
                await steps[index](await open());
            }
        }
    }

    private static Func<ScimAccountProjection, Task> GrantTheReaderRight(
        ScimAccountLab lab
    ) => _ => lab.EditAsync(db =>
    {
        db.Grants.Add(
            new ScimLabGrant
            {
                Account = "main",
                Right = "reader",
                Local = true,
            });

        return Task.CompletedTask;
    });

    /// <summary>Starts the lock of the application beside the first link and keeps its task for the test.</summary>
    private static Func<ScimAccountProjection, Task> LockTheAccountOnce(
        ScimAccountLab lab,
        List<Task> locks
    ) => async _ =>
    {
        lab.Host.Applying = null;
        var work = LockTheAccountAsync(lab);
        locks.Add(work);
        await lab.BlockedOrDoneAsync(work);
    };

    /// <summary>
    ///     Locks the account like the application and repeats the lock when the account changed meanwhile.
    /// </summary>
    private static async Task LockTheAccountAsync(
        ScimAccountLab lab
    )
    {
        for (var attempt = 0;; attempt++)
        {
            try
            {
                await lab.EditAsync(async db =>
                {
                    var account = await db.Accounts.SingleAsync(TestCancellationToken);
                    account.Locked = true;
                    account.Effective = false;
                    account.Version++;
                });

                return;
            }
            catch (Exception error) when (attempt < 2 && LostToTheLink(error))
            {
                // WHY: The link stored its change first or won a deadlock; the application reads the account again.
            }
        }
    }

    // WHY: SqlClient reports no SQLSTATE; it records the engine error number under HelpLink.EvtID.
    // https://learn.microsoft.com/en-us/sql/relational-databases/errors-events/mssqlserver-1205-database-engine-error
    private static bool LostToTheLink(
        Exception error
    ) => error is DbUpdateConcurrencyException
        || (error.GetBaseException() is DbException database
            && (database.SqlState is "40001" or "40P01" || database.Data["HelpLink.EvtID"] is "1205"));

    private Task<ScimAccountLab> StartAsync(
        int databaseLevel,
        int efLevel,
        ScimAccountVariant variant = ScimAccountVariant.SameContext
    ) => ScimAccountLab.StartAsync(Server, databaseLevel, efLevel, variant, TestCancellationToken);

    private static ScimAccountPolicy Policy(
        long generation,
        params string[] groups
    ) => new(
        "tenant",
        "app",
        generation,
        "hr",
        groups.Select(group => new ScimGroupRight("hr", group, "read", "reader")))
    {
        LinkedTenants = ["partner"],
    };
}
