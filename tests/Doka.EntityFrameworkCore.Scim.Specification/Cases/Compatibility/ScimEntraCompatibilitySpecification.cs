using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimEntraLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Activation of the Entra compatibility profile and its protection of the existing inventory.</summary>
public abstract partial class ScimEntraCompatibilitySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimEntraCompatibilitySpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_EmployeeWithDuplicateWorkEmailTypes_RejectsWithTheWorkEmailConflict(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        var id = await lab.ArrangeEmployeeAsync();

        // Act
        var change = await lab.ChangeAsync(Lab.StaffAdmin, "entra", 0, true);

        // Assert
        Assert.False(change.Accepted);
        Assert.Equal(
            new ScimEntraConflictResource(ScimEntraConflict.UserWorkEmails, id),
            Assert.Single(change.Conflicts));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_EmployeeAfterTheDuplicateIsRepaired_IsAccepted(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        var id = await lab.ArrangeEmployeeAsync();
        await lab.WithResourcesAsync(resources => resources.ReplaceAsync(
            Lab.StaffAdmin,
            Lab.Employee,
            id,
            Lab.EmployeeInput(false),
            null,
            cancellationToken));

        // Act
        var change = await lab.ChangeAsync(Lab.StaffAdmin, "entra", 0, true);

        // Assert
        Assert.True(change.Accepted);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ReplaceAsync_DuplicateWorkEmailTypesUnderTheActiveProfile_Returns400InvalidValue(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        var id = await lab.ArrangeEmployeeAsync();
        await lab.WithResourcesAsync(resources => resources.ReplaceAsync(
            Lab.StaffAdmin,
            Lab.Employee,
            id,
            Lab.EmployeeInput(false),
            null,
            cancellationToken));

        await lab.ChangeAsync(Lab.StaffAdmin, "entra", 0, true);

        // Act
        var error = await Record.ExceptionAsync(() => lab.WithResourcesAsync(resources => resources.ReplaceAsync(
            Lab.StaffAdmin,
            Lab.Employee,
            id,
            Lab.EmployeeInput(true),
            null,
            cancellationToken)));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (rejected.Status, rejected.ScimType));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_AdministratorWhoReadsOnlyIds_IsDeniedWithoutConflicts(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeSeedAsync();

        // Act
        var idsOnly = Lab.Admin.WithReadPolicy((_, attribute) => attribute == "id");
        var change = await lab.ChangeAsync(idsOnly, "entra", 0, true);

        // Assert
        Assert.False(change.Accepted);
        Assert.Empty(change.Conflicts);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll, "DisplayMatch")]
    [DatabaseLines(QueryTrackingBehavior.TrackAll, "ScalarMatchKey")]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, "DisplayMatch")]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, "ScalarMatchKey")]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "DisplayMatch")]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "ScalarMatchKey")]
    public async Task ChangeAsync_AdministratorWhoReadsOnlyIds_ChecksTheRuleWithOneExistsQuery(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        string column
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeSeedAsync();
        lab.Log.StartRecording();

        // Act
        await lab.ChangeAsync(Lab.Admin.WithReadPolicy((_, attribute) => attribute == "id"), "entra", 0, true);

        // Assert
        var scan = Assert.Single(lab.Log.Commands, sql => sql.Contains(column, StringComparison.Ordinal));

        // WHY: SQL Server has no Boolean select item, so its existence query wraps EXISTS in CASE WHEN.
        var statement = string.Join(' ', scan.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.True(
            statement.StartsWith("SELECT EXISTS", StringComparison.OrdinalIgnoreCase)
            || statement.StartsWith("SELECT CASE WHEN EXISTS (", StringComparison.OrdinalIgnoreCase),
            scan);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_AdministratorWhoCannotReadEmails_ReportsOnlyTheGroupConflicts(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeSeedAsync();
        var groupOnly = Lab.Admin.WithReadPolicy((_, attribute) => attribute != "emails.value");
        var expected = new[] { lab.IdOf("one"), lab.IdOf("two") }
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Act
        var change = await lab.ChangeAsync(groupOnly, "entra", 0, true);

        // Assert
        Assert.False(change.Accepted);
        Assert.Equal(
            expected,
            change
                .Conflicts
                .Select(item => item.ResourceId)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_ConflictingInventory_RejectsWithoutANewRevision(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeSeedAsync();

        // Act
        var change = await lab.ChangeAsync(Lab.Admin, "entra", 0, true);

        // Assert
        Assert.Equal((false, 0L), (change.Accepted, change.Revision));
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_ConflictingInventory_ReportsBothGroupsForTheDisplayNameRule(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeSeedAsync();
        var expected = new[] { lab.IdOf("one"), lab.IdOf("two") }
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Act
        var change = await lab.ChangeAsync(Lab.Admin, "entra", 0, true);

        // Assert
        Assert.Equal(
            expected,
            change
                .Conflicts
                .Where(item => item.Rule == ScimEntraConflict.GroupDisplayName)
                .Select(item => item.ResourceId)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_ConflictingInventory_ReportsTheUserForTheWorkEmailRule(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeSeedAsync();

        // Act
        var change = await lab.ChangeAsync(Lab.Admin, "entra", 0, true);

        // Assert
        var conflict = Assert.Single(change.Conflicts, item => item.Rule == ScimEntraConflict.UserWorkEmails);
        Assert.Equal(lab.IdOf("user"), conflict.ResourceId);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task Get_ConflictingGroupForAnEntraCaller_Returns503(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeSeedAsync();

        // Act
        var reply = await lab.SendAsync(HttpMethod.Get, "Groups/" + lab.IdOf("two"), actor: "entra");

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_GroupsRepairedWhileTheUserIsHiddenFromTheAdministrator_RejectsWithoutVisibleConflicts(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeSeedAsync();
        await lab.ArrangeAsync(
            "repair-group",
            HttpMethod.Put,
            "Groups/" + lab.IdOf("two"),
            Lab.Group("repaired"),
            HttpStatusCode.OK);

        var groupOnly = Lab.Admin.WithReadPolicy((_, attribute) => attribute != "emails.value");

        // Act
        var change = await lab.ChangeAsync(groupOnly, "entra", 0, true);

        // Assert
        Assert.Equal((false, 0L), (change.Accepted, change.Revision));
        Assert.Empty(change.Conflicts);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_ActivationRacingAConflictingWrite_ActivatesAndRejectsTheWrite(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeRepairedAsync();

        // Act
        var race = await lab.RaceActivationAsync(0);

        // Assert
        Assert.Equal((true, true, HttpStatusCode.Conflict), race);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_SecondBindingAfterTheActivation_IsAccepted(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeRepairedAsync();
        await lab.RaceActivationAsync(0);

        // Act
        var change = await lab.ChangeAsync(Lab.Admin, "another", 1, true);

        // Assert
        Assert.True(change.Accepted);
    }

    private static Action<DbContextOptionsBuilder> Configure(
        ScimTestDatabase database,
        QueryTrackingBehavior tracking
    ) => options =>
    {
        options.UseQueryTrackingBehavior(tracking);
        database.UseHost(options);
    };
}
