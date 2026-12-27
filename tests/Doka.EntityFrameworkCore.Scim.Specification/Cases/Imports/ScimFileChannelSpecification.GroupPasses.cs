using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A Group record written in two passes reports what both passes stored together.</summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RunAsync_SecondPassAddsAGroupToAnUnchangedGroup_ReportsUpdated(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimFileLab.StartAsync(database, cancellationToken);
        var created = await RunAsync(
            lab,
            Snapshot([], [Group(1, "a", "A")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        var id = Id(created, 1, ScimSourceSyncKind.Group);

        // Act
        var report = await RunAsync(
            lab,
            Snapshot([], [Group(1, "a", "A", "b"), Group(2, "b", "B")]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        Assert.Equal([(1L, ScimSourceSyncOutcome.Updated), (2L, ScimSourceSyncOutcome.Created)], Rows(report));
        Assert.Equal([Id(report, 2, ScimSourceSyncKind.Group)], await MembersAsync(lab, id, cancellationToken));

        Assert.Equal(
            2,
            Assert.Single(
                    await ReadAsync(lab, ScimIdentityResourceTypes.Group, cancellationToken),
                    group => group.ResourceId == id)
                .Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task RunAsync_SecondPassMissesItsMember_NamesTheStoredFirstOutcome(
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
            Snapshot([], [Group(1, "a", "A", "b"), new ScimSourceRow(2, JsonElement.Parse("""{"id":"b"}"""))]),
            ScimSourceSyncMode.Changes,
            cancellationToken);

        // Assert
        var result = report.Results.Single(result => result.Position == 1);
        Assert.Equal(
            (ScimSourceSyncOutcome.MissingMember, ScimSourceSyncOutcome.Created),
            (result.Outcome, result.CommittedOutcome));

        Assert.Single(await ReadAsync(lab, ScimIdentityResourceTypes.Group, cancellationToken));
    }
}
