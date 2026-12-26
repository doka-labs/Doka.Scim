namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceCreatorSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ChangeAsync_CreatorDelegatesTheDevice_RecordsWhoGrantedWhatToWhom(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);

        // Act
        await retirement.ArrangeAsync(RetirementStage.CreatorGranted);

        // Assert
        var change = Assert.Single(await ReadChangesAsync(retirement));
        Assert.Equal(KeyOf(retirement.Id), change.ResourceKey);
        Assert.Equal(ActorKey(ScimDeviceCreatorValues.Peer), change.ActorKey);
        Assert.Equal(ActorKey(ScimDeviceCreatorValues.Owner), change.AdministratorKey);
        Assert.Equal(("ticket", "v1", false), (change.Reason, change.Generation, change.Paused));
        Assert.Equal(ScimDeviceDelegatedOperations.Read | ScimDeviceDelegatedOperations.Replace, change.Operations);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ChangeAdministrativeBasisAsync_BasisGrantedAndWithdrawn_RecordsAdministratorBasisReasonAndPolicy(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.BasesGranted);

        // Act
        await retirement.ArrangeAsync(RetirementStage.ReadBasisWithdrawn);

        // Assert
        var changes = (await ReadChangesAsync(retirement))
            .Where(change => change.Generation == "v2")
            .ToArray();

        Assert.Equal(
            [
                ScimDeviceDelegatedOperations.Read,
                ScimDeviceDelegatedOperations.Replace,
                ScimDeviceDelegatedOperations.None,
            ],
            changes.Select(change => change.Operations));

        Assert.All(
            changes,
            change =>
            {
                Assert.Equal(KeyOf(retirement.Id), change.ResourceKey);
                Assert.Equal(ActorKey(ScimDeviceCreatorValues.Retirement.Other), change.ActorKey);
                Assert.Equal(ActorKey(ScimDeviceCreatorValues.Admin), change.AdministratorKey);
                Assert.Equal(
                    "ticket",
                    ReasonOf(change, "reason")
                        .GetString());
            });

        var bases = changes
            .Select(change => ReasonOf(change, "basisKey")
                .GetString())
            .ToArray();

        Assert.Equal(bases[0], bases[2]);
        Assert.NotEqual(bases[0], bases[1]);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReconcileCreatorAsync_VerifiedRetirement_RecordsTheOriginAndEvidenceOfThePause(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.Verified);

        // Act
        await retirement.ArrangeAsync(RetirementStage.Retired);

        // Assert
        var pause = Assert.Single(await ReadChangesAsync(retirement), change => change.Paused);
        Assert.Equal(KeyOf(retirement.Id), pause.ResourceKey);
        Assert.Equal(ActorKey(ScimDeviceCreatorValues.Peer), pause.ActorKey);
        Assert.Equal(ActorKey(ScimDeviceCreatorValues.Admin), pause.AdministratorKey);
        Assert.Equal(retirement.Decision.PolicyGeneration, pause.Generation);
        Assert.Equal(
            ActorKey(ScimDeviceCreatorValues.Owner),
            ReasonOf(pause, "creator")
                .GetString());

        Assert.Equal(
            retirement.Decision.Incarnation,
            ReasonOf(pause, "Incarnation")
                .GetString());

        Assert.Equal(
            retirement.Decision.Revision,
            ReasonOf(pause, "Revision")
                .GetInt64());

        Assert.Equal(
            retirement.Decision.Evidence,
            ReasonOf(pause, "Evidence")
                .GetString());

        Assert.True(
            ReasonOf(pause, "PermanentlyRetired")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReconcileCreatorAsync_HostWithoutALifecycleAuthority_Returns404AndKeepsThePeerRights(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint, false);
        await retirement.ArrangeAsync(RetirementStage.Verified);

        // Act
        var error = await Record.ExceptionAsync(() => retirement.Grants.ReconcileCreatorAsync(
            ScimDeviceCreatorValues.Admin,
            retirement.Decision,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.NotNull(
            await retirement.Current.GetAsync(
                ScimDeviceCreatorValues.Peer,
                retirement.Type,
                retirement.Id,
                TestCancellationToken));

        Assert.Null(
            await Record.ExceptionAsync(() => retirement.ReplaceAsync(
                retirement.Current,
                ScimDeviceCreatorValues.Peer)));
    }

    private static Task<ScimDeviceGrantChange[]> ReadChangesAsync(
        Retirement retirement
    ) => retirement
        .Db
        .Set<ScimDeviceGrantChange>()
        .AsNoTracking()
        .OrderBy(change => change.UtcTicks)
        .ThenBy(change => change.Revision)
        .ToArrayAsync(TestCancellationToken);

    private static string KeyOf(
        string resourceId
    ) => ScimIdentityReservation.KeyFor(
        ScimDeviceCreatorValues.Owner.TenantId,
        ScimDeviceCreatorValues.Owner.SourceId,
        resourceId);

    private static string ActorKey(
        ScimProvisioningScope actor
    ) => ScimDeviceGrants.ActorKey(actor, actor.ActorId);

    private static JsonElement ReasonOf(
        ScimDeviceGrantChange change,
        string field
    ) => JsonSerializer
        .Deserialize<JsonElement>(change.Reason)
        .GetProperty(field);
}
