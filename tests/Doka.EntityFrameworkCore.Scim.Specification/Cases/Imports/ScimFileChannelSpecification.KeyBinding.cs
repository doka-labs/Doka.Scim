using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A run writes the resource its key selects at the time of the write: a key that moved, or that several resources
/// carry since the plan, ends the record without a write to either resource.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines(1)]
    [DatabaseLines(2)]
    public async Task RunAsync_KeyLostBeforeTheReplacement_ReportsConflictAndKeepsTheUser(
        int databaseLevel,
        int efLevel,
        int authorization
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", "1001", "Engineer"), cancellationToken);
        Before(
            lab,
            ScimProvisioningOperation.Replace,
            authorization,
            (current, token) => current.ReplaceUserAsync(id, ScimUser("anna", "9999", "Engineer"), token));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna.berg")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Conflict)], Rows(report));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal(("anna", "9999"), (Text(user, "userName"), Text(user, "externalId")));
        Assert.Single(await ReadAsync(lab, null, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_KeyMovedToAnotherUserBeforeTheReplacement_WritesNeither(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var first = await lab.CreateUserAsync(ScimUser("anna", "1001", null), cancellationToken);
        var second = await lab.CreateUserAsync(ScimUser("ben", "1002", null), cancellationToken);
        Before(
            lab,
            ScimProvisioningOperation.Replace,
            2,
            async (current, token) =>
            {
                await current.ReplaceUserAsync(first, ScimUser("anna", "9999", null), token);
                await current.ReplaceUserAsync(second, ScimUser("ben", "1001", null), token);
            });

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna.berg")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Conflict)], Rows(report));
        Assert.Equal(
            "anna",
            Text(await GetAsync(lab, ScimIdentityResourceTypes.User, first, cancellationToken), "userName"));

        Assert.Equal(
            "ben",
            Text(await GetAsync(lab, ScimIdentityResourceTypes.User, second, cancellationToken), "userName"));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task RunAsync_ExtraSourceKeyLostBeforeThePatch_ReportsConflictAndPatchesNothing(
        int databaseLevel,
        int efLevel,
        bool customKey
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", "e-1", null, "e-1"), cancellationToken);
        Before(
            lab,
            ScimProvisioningOperation.Patch,
            2,
            (current, token) => current.ReplaceUserAsync(
                id,
                customKey
                    ? ScimUser("anna", "e-1", null, "e-9")
                    : ScimUser("anna", "e-9", null, "e-1"),
                token));

        // Act
        var report = await lab.RunAsync(
            Extra(
                customKey
                    ? new ScimFilterPath(ScimFileLab.BadgeSchema, "badge", null)
                    : null),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Conflict)], Rows(report));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Null(Text(user, "locale"));
        Assert.Null(CostCenter(user));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceKeyOnASecondUserBeforeThePatch_ReportsAmbiguousTargetAndPatchesNeither(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await lab.CreateUserAsync(ScimUser("anna", "e-1", null), cancellationToken);
        Before(
            lab,
            ScimProvisioningOperation.Patch,
            2,
            (current, token) => current.CreateUserAsync(ScimUser("anne", "e-1", null), token));

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.AmbiguousTarget)], Rows(report));
        var stored = await ReadAsync(lab, null, cancellationToken);
        Assert.Equal(2, stored.Count);
        foreach (var row in stored)
        {
            var user = await GetAsync(lab, ScimIdentityResourceTypes.User, row.ResourceId, cancellationToken);
            Assert.Null(Text(user, "locale"));
        }
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_UnrelatedFieldChangedBeforeThePatch_StillPatchesTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("anna", "e-1", "Engineer"), cancellationToken);
        Before(
            lab,
            ScimProvisioningOperation.Patch,
            2,
            (current, token) => current.ReplaceUserAsync(id, ScimUser("anna", "e-1", "Director"), token));

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-1", "de-DE", "C-1")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal(("Director", "de-DE"), (Text(user, "title"), Text(user, "locale")));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task RunAsync_ScimClientStoresTheKeyBeforeTheCreation_StoresOneUserAndReplacesIt(
        int databaseLevel,
        int efLevel,
        bool changedSinceItsCreation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        string? winner = null;
        BeforeCreation(
            lab,
            async (current, token) =>
            {
                if (!changedSinceItsCreation)
                {
                    winner = await current.CreateUserAsync(ScimUser("anne", "1001", null), token);

                    return;
                }

                // WHY: The first change of a created User releases the claim its channel created it under.
                var created = await RunAsync(
                    current,
                    Snapshot([User(1, "1001", "anne")]),
                    ScimSourceSyncMode.Changes,
                    token);

                winner = Id(created, 1);
                await current.ReplaceUserAsync(winner, ScimUser("anne", "1001", "Engineer"), token);
            });

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated)], Rows(report));
        var stored = Assert.Single(await ReadAsync(lab, null, cancellationToken));
        Assert.Equal((winner, "1001"), (stored.ResourceId, stored.ExternalId));
        Assert.Equal(winner, Id(report, 1));
    }

    [Theory]
    [DatabaseLines("2002", "1001", false)]
    [DatabaseLines("2002", "1001", true)]
    [DatabaseLines("2002", "7777", false)]
    [DatabaseLines(null, "7777", false)]
    [DatabaseLines("2002", null, true)]
    public async Task RunAsync_KeyOfAnUnlistedUserChangedBeforeItsRemoval_ReportsConflictAndKeepsTheUser(
        int databaseLevel,
        int efLevel,
        string? planned,
        string? current,
        bool delete
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var id = await lab.CreateUserAsync(ScimUser("leo", planned, null), cancellationToken);
        Before(
            lab,
            delete
                ? ScimProvisioningOperation.Delete
                : ScimProvisioningOperation.Patch,
            2,
            (other, token) => other.ReplaceUserAsync(id, ScimUser("leo", current, null), token));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Complete,
            cancellationToken,
            Definition(
                delete
                    ? ScimSourceRemoval.Delete
                    : ScimSourceRemoval.Deactivate));

        // Assert
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Conflict)], Removals(report));
        var user = await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken);
        Assert.Equal(current, Text(user, "externalId"));
        Assert.False(user.TryGetProperty("active", out var active) && !active.GetBoolean());
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ExtraSourceUserListedAgainBeforeItsClearing_ReportsConflictAndKeepsItsFields(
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

        Before(
            lab,
            ScimProvisioningOperation.Patch,
            2,
            (current, token) => current.ReplaceUserAsync(id, ScimUser("anna", "e-2", null, costCenter: "C-1"), token));

        // Act
        var report = await lab.RunAsync(
            Extra(),
            Snapshot([Extra(1, "e-2", "fr-FR", "C-2")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.MissingTarget)], Rows(report));
        Assert.Equal([(ScimSourceSyncKind.User, ScimSourceSyncOutcome.Conflict)], Removals(report));
        Assert.Equal("C-1", CostCenter(await GetAsync(lab, ScimIdentityResourceTypes.User, id, cancellationToken)));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task RunAsync_MemberKeyMovedBeforeTheGroupIsWritten_ReportsConflictAndKeepsTheMembers(
        int databaseLevel,
        int efLevel,
        bool moved
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var arranged = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna"), User(2, "1002", "ben")], [Group(1, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        var (first, second) = (Id(arranged, 1), Id(arranged, 2));
        Before(
            lab,
            ScimProvisioningOperation.Replace,
            2,
            async (current, token) =>
            {
                await current.ReplaceUserAsync(second, ScimUser("ben", "9999", null), token);
                if (moved)
                {
                    await current.CreateUserAsync(ScimUser("cleo", "1002", null), token);
                }
            });

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Group(1, "staff", "Staff", "1001", "1002")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Conflict)], Rows(report));
        Assert.Equal([first], await MembersAsync(lab, Id(arranged, 1, ScimSourceSyncKind.Group), cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_GroupKeyLostBeforeTheReplacement_ReportsConflictAndKeepsTheGroup(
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

        var id = Id(arranged, 1, ScimSourceSyncKind.Group);
        Before(
            lab,
            ScimProvisioningOperation.Replace,
            2,
            (current, token) => current.RenameGroupAsync(id, "Staff", "former-staff", token));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Group(1, "staff", "Team", "1001")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Conflict)], Rows(report));
        var group = await GetAsync(lab, ScimIdentityResourceTypes.Group, id, cancellationToken);
        Assert.Equal(("Staff", "former-staff"), (Text(group, "displayName"), Text(group, "externalId")));
    }

    /// <remarks>
    /// The first group names a group that a later record creates, so a second pass adds that member. The user it
    /// already contains loses its key before that pass.
    /// </remarks>
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task RunAsync_MemberKeyLostBeforeTheSecondPass_ReportsConflictAndAddsNoMember(
        int databaseLevel,
        int efLevel,
        bool nestedGroup
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var arranged = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        var user = Id(arranged, 1);
        Before(
            lab,
            ScimProvisioningOperation.Replace,
            2,
            async (current, token) =>
            {
                if (nestedGroup)
                {
                    var nested =
                        (await ReadAsync(current, ScimIdentityResourceTypes.Group, token)).Single(row
                            => row.ExternalId == "nested");

                    await current.RenameGroupAsync(nested.ResourceId, "Nested", "former-nested", token);
                }
                else
                {
                    await current.ReplaceUserAsync(user, ScimUser("anna", "9999", null), token);
                }
            });

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Group(1, "staff", "Staff", "1001", "nested"), Group(2, "nested", "Nested")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Conflict), (2L, ScimSourceSyncOutcome.Created)], Rows(report));

        Assert.Equal([user], await MembersAsync(lab, Id(report, 1, ScimSourceSyncKind.Group), cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ForeignTenantStoresTheKeyBeforeTheCreation_StillCreatesTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        BeforeCreation(
            lab,
            static (current, token) => current.CallAsync((services, scope) => services
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    new ScimProvisioningScope("another-tenant", scope.SourceId, "importer").WithServiceBase(
                        new Uri("https://scim.example/scim/v2/")),
                    ScimFileLab.UserType,
                    ScimResourceInputValidator.Parse(
                        Encoding.UTF8.GetBytes(ScimUser("anne", "1001", null)),
                        ScimFileLab.UserType),
                    token)));

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Created)], Rows(report));
    }

    /// <summary>
    ///     Runs an intervention once, before the given authorization of the operation, counted from one. A write
    ///     resolves its access when it starts and again right before it reaches the store.
    /// </summary>
    private static void Before(
        ScimFileLab lab,
        ScimProvisioningOperation operation,
        int authorization,
        Func<ScimFileLab, CancellationToken, Task> intervention
    )
    {
        var arrivals = 0;
        lab.BeforeAccess = (requested, token) =>
        {
            if (requested != operation
                || ++arrivals != authorization)
            {
                return Task.CompletedTask;
            }

            lab.BeforeAccess = (_, _) => Task.CompletedTask;

            return intervention(lab, token);
        };
    }
}
