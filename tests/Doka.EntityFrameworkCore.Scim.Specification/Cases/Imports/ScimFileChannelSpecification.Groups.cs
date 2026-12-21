using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_NestedAndCyclicGroups_ResolveEveryMember(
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
            Snapshot(
                [User(1, "1001", "anna"), User(2, "1002", "ben")],
                [
                    Group(1, "all", "All", "1001", "staff"),
                    Group(2, "staff", "Staff", "1002", "all"),
                ]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.All(report.Results, result => Assert.Equal(ScimSourceSyncOutcome.Created, result.Outcome));
        var all = Id(report, 1, ScimSourceSyncKind.Group);
        var staff = Id(report, 2, ScimSourceSyncKind.Group);
        Assert.Equal(
            new[] { Id(report, 1), staff }.Order(StringComparer.Ordinal),
            await MembersAsync(lab, all, cancellationToken));

        Assert.Equal(
            new[] { Id(report, 2), all }.Order(StringComparer.Ordinal),
            await MembersAsync(lab, staff, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_GroupWithAnUnknownMember_ReportsMissingMemberAndWritesNoGroup(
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
            Snapshot([User(1, "1001", "anna")], [Group(1, "staff", "Staff", "1001", "9999")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(
            ScimSourceSyncOutcome.MissingMember,
            report.Results.Single(result => result.Kind == ScimSourceSyncKind.Group)
                .Outcome);

        Assert.Empty(await ReadAsync(lab, ScimIdentityResourceTypes.Group, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_ChangeOfMembers_ReplacesTheMembersOfTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var users = new[] { User(1, "1001", "anna"), User(2, "1002", "ben") };
        var first = await RunAsync(
            lab,
            Snapshot(users, [Group(1, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot(users, [Group(1, "staff", "Staff", "1002")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(
            ScimSourceSyncOutcome.Updated,
            report.Results.Single(result => result.Kind == ScimSourceSyncKind.Group)
                .Outcome);

        Assert.Equal(
            [Id(first, 2)],
            await MembersAsync(lab, Id(report, 1, ScimSourceSyncKind.Group), cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_CompleteFileWithoutAGroupAndItsUser_DeletesTheGroupBeforeDeactivatingTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        await RunAsync(
            lab,
            Snapshot(
                [User(1, "1001", "anna"), User(2, "1002", "ben")],
                [Group(1, "staff", "Staff", "1001"), Group(2, "former", "Former", "1002")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([User(1, "1001", "anna")], [Group(1, "staff", "Staff", "1001")]),
            ScimSourceSyncMode.Complete,
            cancellationToken);

        // Assert
        Assert.Equal(
            [
                (ScimSourceSyncKind.Group, ScimSourceSyncOutcome.Deleted),
                (ScimSourceSyncKind.User, ScimSourceSyncOutcome.Deactivated),
            ],
            Removals(report));

        var groups = await ReadAsync(lab, ScimIdentityResourceTypes.Group, cancellationToken);
        Assert.Equal(["staff"], groups.Select(group => group.ExternalId));
    }
}
