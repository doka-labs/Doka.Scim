using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines("""{"id":"staff","name":"Team"}""")]
    [DatabaseLines("""{"id":"staff","name":"Team","members":null}""")]
    public async Task RunAsync_ChangeRowWithoutMemberKeys_RenamesTheGroupAndKeepsItsMembers(
        int databaseLevel,
        int efLevel,
        string row
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var first = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")], [Group(1, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        var group = Id(first, 1, ScimSourceSyncKind.Group);

        // Act
        var report = await RunAsync(lab, Snapshot([], [Raw(1, row)]), ScimSourceSyncMode.Changes, cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        Assert.Equal([Id(first, 1)], await MembersAsync(lab, group, cancellationToken));
        Assert.Equal("Team", await DisplayNameAsync(lab, group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChangeRowWithoutMemberKeysForMembersTheChannelCannotRead_KeepsThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var first = await RunAsync(
            lab,
            Snapshot(
                [User(1, "1001", "anna")],
                [Group(1, "inner", "Inner"), Group(2, "staff", "Staff", "1001", "inner")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        var group = Id(first, 2, ScimSourceSyncKind.Group);
        var members = await MembersAsync(lab, group, cancellationToken);
        var rename = Snapshot([], [Raw(1, """{"id":"staff","name":"Team"}""")]);
        lab.CanReadField = (_, field) => !field.StartsWith("members", StringComparison.OrdinalIgnoreCase);

        // Act
        var report = await RunAsync(lab, rename, ScimSourceSyncMode.Changes, cancellationToken);
        var repeated = await RunAsync(lab, rename, ScimSourceSyncMode.Changes, cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        Assert.Equal([(1L, ScimSourceSyncOutcome.Unchanged)], Rows(repeated));
        Assert.Equal(2, members.Length);
        Assert.Equal(members, await MembersAsync(lab, group, cancellationToken));
        Assert.Equal("Team", await DisplayNameAsync(lab, group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChangeRowWithEmptyMemberKeys_RemovesEveryMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var first = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")], [Group(1, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Group(1, "staff", "Staff")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        Assert.Empty(await MembersAsync(lab, Id(first, 1, ScimSourceSyncKind.Group), cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CompleteRowWithoutMemberKeys_RemovesEveryMember(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var users = new[] { User(1, "1001", "anna") };
        var first = await RunAsync(
            lab,
            Snapshot(users, [Group(1, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot(users, [Raw(1, """{"id":"staff","name":"Staff"}""")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(
            ScimSourceSyncOutcome.Updated,
            report.Results.Single(result => result.Kind == ScimSourceSyncKind.Group)
                .Outcome);

        Assert.Empty(await MembersAsync(lab, Id(first, 1, ScimSourceSyncKind.Group), cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChangeRowWithoutMemberKeysForANewGroup_CreatesItWithoutMembers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Raw(1, """{"id":"staff","name":"Staff"}""")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Created)], Rows(report));
        Assert.Empty(await MembersAsync(lab, Id(report, 1, ScimSourceSyncKind.Group), cancellationToken));
    }

    // WHY: The kept members are read in their own unit before the replacement unit starts. A second run that changes
    // the members in that gap must not be undone by the replacement, so the first run reports a conflict and writes
    // nothing.
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_MembersChangedAfterTheyWereKept_ReportsConflictAndKeepsTheNewMembers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var intervention = new AfterMembersRead();
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, intervention);
        var users = new[] { User(1, "1001", "anna"), User(2, "1002", "ben") };
        var first = await RunAsync(
            lab,
            Snapshot(users, [Group(1, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        var group = Id(first, 1, ScimSourceSyncKind.Group);
        intervention.Arm(
            lab,
            static (current, token) => RunAsync(
                current,
                Snapshot([], [Group(1, "staff", "Staff", "1002")]),
                ScimSourceSyncMode.Changes,
                token));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Raw(1, """{"id":"staff","name":"Team"}""")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.True(intervention.Ran);
        Assert.Equal([(1L, ScimSourceSyncOutcome.Conflict)], Rows(report));
        Assert.Equal([Id(first, 2)], await MembersAsync(lab, group, cancellationToken));
        Assert.Equal("Staff", await DisplayNameAsync(lab, group, cancellationToken));
    }

    private static ScimSourceRow Raw(
        long position,
        string json
    )
    {
        using var document = JsonDocument.Parse(json);

        return new ScimSourceRow(position, document.RootElement.Clone());
    }

    private static async Task<string?> DisplayNameAsync(
        ScimFileLab lab,
        string id,
        CancellationToken cancellationToken
    ) => (await GetAsync(lab, ScimIdentityResourceTypes.Group, id, cancellationToken))
        .GetProperty("displayName")
        .GetString();

    /// <summary>
    ///     Runs an intervention once, when the context starts its first transaction after it read Group members.
    /// </summary>
    private sealed class AfterMembersRead : DbCommandInterceptor, IDbTransactionInterceptor
    {
        private Func<ScimFileLab, CancellationToken, Task>? _intervention;
        private ScimFileLab? _lab;
        private volatile bool _membersRead;
        private int _taken;

        internal bool Ran { get; private set; }

        public async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_intervention is { } intervention
                && _lab is { } lab
                && _membersRead
                && Interlocked.Exchange(ref _taken, 1) == 0)
            {
                await intervention(lab, cancellationToken);
                Ran = true;
            }

            return result;
        }

        /// <summary>Starts watching for the read of Group members; earlier reads do not count.</summary>
        internal void Arm(
            ScimFileLab lab,
            Func<ScimFileLab, CancellationToken, Task> intervention
        )
        {
            _lab = lab;
            _intervention = intervention;
            _membersRead = false;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_intervention is not null
                && command.CommandText.Contains("ScimGroupMembers", StringComparison.Ordinal))
            {
                _membersRead = true;
            }

            return ValueTask.FromResult(result);
        }
    }
}
