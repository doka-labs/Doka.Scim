using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A run writes and removes only what its complete selection still proves: a User comes before a Group with the same
/// key, an incomplete file clears nothing, and a resource somebody else changed since the plan stays.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines(1, ScimSourceSyncOutcome.Conflict)]
    [DatabaseLines(2, ScimSourceSyncOutcome.AmbiguousTarget)]
    public async Task RunAsync_UsersReceiveTheKeyOfAMemberGroupBeforeTheWrite_KeepsTheMembers(
        int databaseLevel,
        int efLevel,
        int users,
        ScimSourceSyncOutcome expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var arranged = await RunAsync(
            lab,
            Snapshot([], [Group(1, "all", "Everyone"), Group(2, "nested", "Nested")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        Before(lab, ScimProvisioningOperation.Replace, 2, (current, token) => CreateUsersAsync(current, users, token));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Group(1, "all", "Everyone", "nested")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, expected)], Rows(report));
        Assert.Empty(await MembersAsync(lab, Id(arranged, 1, ScimSourceSyncKind.Group), cancellationToken));
    }

    [Theory]
    [DatabaseLines(1, ScimSourceSyncOutcome.Conflict)]
    [DatabaseLines(2, ScimSourceSyncOutcome.AmbiguousTarget)]
    public async Task RunAsync_UsersReceiveTheKeyOfAMemberGroupBeforeTheSecondPass_AddsNoMember(
        int databaseLevel,
        int efLevel,
        int users,
        ScimSourceSyncOutcome expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        Before(lab, ScimProvisioningOperation.Replace, 2, (current, token) => CreateUsersAsync(current, users, token));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Group(1, "all", "Everyone", "nested"), Group(2, "nested", "Nested")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, expected), (2L, ScimSourceSyncOutcome.Created)], Rows(report));
        Assert.Equal(ScimSourceSyncOutcome.Created, report.Results[0].CommittedOutcome);
        Assert.Empty(await MembersAsync(lab, Id(report, 1, ScimSourceSyncKind.Group), cancellationToken));
    }

    [Theory]
    [DatabaseLines(true, true, true)]
    [DatabaseLines(true, false, false)]
    [DatabaseLines(false, true, true)]
    [DatabaseLines(false, false, true)]
    public async Task RunAsync_CompleteExtraFile_ClearsMembersOnlyWithAMemberKeysField(
        int databaseLevel,
        int efLevel,
        bool namesMembers,
        bool foreign,
        bool keeps
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var user = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        var group = await ClientGroupAsync(
            lab,
            "g-1",
            foreign
                ? ",\"members\":[{\"value\":\"" + user + "\"}]"
                : string.Empty,
            cancellationToken);

        if (!foreign)
        {
            await RunGroupAsync(
                lab,
                """{"id":"g-1","members":["e-1"]}""",
                ScimSourceSyncMode.Changes,
                cancellationToken);
        }

        // Act
        var report = await lab.RunAsync(
            namesMembers
                ? Shared()
                : WithoutMembers(),
            Records("""{"number":"e-1"}"""),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(keeps, report.FieldRemovals.IsEmpty);
        Assert.Equal(
            keeps
                ? [user]
                : [],
            await MembersAsync(lab, group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_FieldLeftTheMapOfAnExtraSource_KeepsItOnAnUnlistedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
        await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await lab.RunAsync(LocaleOnly(), Snapshot([]), ScimSourceSyncMode.Complete, cancellationToken);

        // Assert
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Cleared)], Removals(report));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal((null, "C-1"), (Text(user, "locale"), CostCenter(user)));
    }

    [Theory]
    [DatabaseLines("""{"number":"e-1","cost":"C-2"}""")]
    [DatabaseLines("""{"number":"e-1","cost":"C-2","locale":null}""")]
    public async Task RunAsync_CompleteExtraFileWithAnUnreadUser_ChangesFieldsAndClearsOnlyTheGroup(
        int databaseLevel,
        int efLevel,
        string record
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken, sharedWriters: true);
        var user = await ClientUserAsync(lab, "e-1", string.Empty, cancellationToken);
        var group = await ClientGroupAsync(lab, "g-1", string.Empty, cancellationToken);
        await ChangeAsync(lab, """{"number":"e-1","cost":"C-1","locale":"de-DE"}""", cancellationToken);
        await RunGroupAsync(lab, """{"id":"g-1","members":["e-1"]}""", ScimSourceSyncMode.Changes, cancellationToken);

        // Act
        var report = await lab.RunAsync(
            Shared(),
            Snapshot(Parsed([record]), Parsed(["""{"id":"g-1"}"""])) with
            {
                UnreadUsers = [new ScimUnreadRecord(2, "unread")],
            },
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal((true, false), (report.UserRemovalsWithheld, report.GroupRemovalsWithheld));
        Assert.Equal(["members"], report.FieldRemovals.Select(removal => removal.Field));
        var stored = await GetAsync(lab, ScimFileLab.UserType, user, cancellationToken);
        Assert.Equal(("de-DE", "C-2"), (Text(stored, "locale"), StoredCostCenter(stored)));
        Assert.Empty(await MembersAsync(lab, group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CompleteMainFileWithAnUnreadGroup_KeepsTheMembersARecordDoesNotName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var arranged = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")], [Group(1, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")], Parsed(["""{"id":"staff","name":"Team"}"""])) with
            {
                UnreadGroups = [new ScimUnreadRecord(2, "unread")],
            },
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.True(report.GroupRemovalsWithheld);
        var id = Id(arranged, 1, ScimSourceSyncKind.Group);
        var group = await GetAsync(lab, ScimIdentityResourceTypes.Group, id, cancellationToken);
        Assert.Equal("Team", Text(group, "displayName"));
        Assert.Equal([Id(arranged, 1)], await MembersAsync(lab, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimSourceRemoval.Delete, "title")]
    [DatabaseLines(ScimSourceRemoval.Delete, "key")]
    [DatabaseLines(ScimSourceRemoval.Delete, "group")]
    [DatabaseLines(ScimSourceRemoval.Deactivate, "title")]
    [DatabaseLines(ScimSourceRemoval.Deactivate, "key")]
    [DatabaseLines(ScimSourceRemoval.Deactivate, "group")]
    public async Task RunAsync_AnotherWriterChangesAnUnlistedUserBeforeItsRemoval_ReportsConflictAndKeepsTheUser(
        int databaseLevel,
        int efLevel,
        ScimSourceRemoval removal,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var arranged = await RunAsync(
            lab,
            Snapshot(
                [User(1, "1001", "anna"), User(2, "2002", "leo")],
                [Group(1, "staff", "Staff", "1001", "2002")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        var (id, group) = (Id(arranged, 2), Id(arranged, 1, ScimSourceSyncKind.Group));
        Before(
            lab,
            removal == ScimSourceRemoval.Delete
                ? ScimProvisioningOperation.Delete
                : ScimProvisioningOperation.Patch,
            2,
            async (current, token) =>
            {
                switch (change)
                {
                    case "title":
                        await current.ReplaceUserAsync(id, ScimUser("leo", "2002", "Engineer"), token);
                        break;
                    case "key":
                        await current.ReplaceUserAsync(id, ScimUser("leo", "9999", null), token);
                        await current.ReplaceUserAsync(id, ScimUser("leo", "2002", null), token);
                        break;
                    default:
                        await current.RenameGroupAsync(group, "Team", "staff", token);
                        break;
                }
            });

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")], [Group(1, "staff", "Staff", "1001", "2002")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            Definition(removal));

        // Assert
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Conflict)], Removals(report));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.False(user.TryGetProperty("active", out var active) && !active.GetBoolean());
    }

    [Theory]
    [DatabaseLines(ScimSourceRemoval.Delete, true)]
    [DatabaseLines(ScimSourceRemoval.Delete, false)]
    [DatabaseLines(ScimSourceRemoval.Deactivate, true)]
    [DatabaseLines(ScimSourceRemoval.Deactivate, false)]
    public async Task RunAsync_OwnGroupWritesChangeAnUnlistedUser_StillRemovesTheUser(
        int databaseLevel,
        int efLevel,
        ScimSourceRemoval removal,
        bool listsTheGroup
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(
            lab,
            Snapshot(
                [User(1, "1001", "anna"), User(2, "2002", "leo")],
                [Group(1, "staff", "Staff", "1001", "2002")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot(
                [User(1, "1001", "anna")],
                listsTheGroup
                    ? [Group(1, "staff", "Team", "1001")]
                    : []),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            Definition(removal));

        // Assert
        var removed = removal == ScimSourceRemoval.Delete
            ? ScimSourceSyncOutcome.Deleted
            : ScimSourceSyncOutcome.Deactivated;

        Assert.Equal(
            listsTheGroup
                ? [(ScimSourceSyncKind.User, removed)]
                : [(ScimSourceSyncKind.Group, ScimSourceSyncOutcome.Deleted), (ScimSourceSyncKind.User, removed)],
            Removals(report));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task RunAsync_TwoSpellingsOfOneUserName_ReportsDuplicateKeyAndCountsTheUserAsListed(
        int databaseLevel,
        int efLevel,
        bool blocked
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", null, null), cancellationToken);
        await lab.CreateUserAsync(ScimUser("ben", null, null), cancellationToken);
        var channel = Extra(new ScimFilterPath(null, "userName", null), minimum: 1);
        await lab.RunAsync(
            channel,
            Snapshot([Extra(1, "anna", "de-DE", "C-1"), Extra(2, "ben", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        ScimSourceRow[] aliases = [Extra(1, "anna", "fr-FR", "C-2"), Extra(2, "ANNA", "it-IT", "C-3")];

        // Act
        var report = await lab.RunAsync(
            channel,
            Snapshot(
                blocked
                    ? aliases
                    : [.. aliases, Extra(3, "ben", "de-DE", "C-1")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(blocked, report.Blocked);
        Assert.Equal(
            [ScimSourceSyncOutcome.DuplicateKey, ScimSourceSyncOutcome.DuplicateKey],
            Rows(report)
                .Take(2)
                .Select(row => row.Outcome));

        Assert.Equal(
            blocked
                ? null
                : id,
            report.Results[0].ResourceId);

        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal(("de-DE", "C-1"), (Text(user, "locale"), CostCenter(user)));
    }

    /// <summary>The shared extra file with a Group format that names no members.</summary>
    private static ScimFileChannel WithoutMembers() => new(
        ScimFileLab.ExtraChannel,
        Shared().Users,
        ScimSourceRemoval.Deactivate,
        new ScimFileResource(new ScimImportMap(ScimIdentityResourceTypes.Group, []), ["id"]));

    private static async Task CreateUsersAsync(
        ScimFileLab lab,
        int count,
        CancellationToken cancellationToken
    )
    {
        for (var index = 1; index <= count; index++)
        {
            await lab.CreateUserAsync(ScimUser("nested-" + index, "nested", null), cancellationToken);
        }
    }
}
