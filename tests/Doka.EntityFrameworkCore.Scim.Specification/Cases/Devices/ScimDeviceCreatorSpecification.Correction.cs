namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceCreatorSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReconcileCreatorAsync_CorrectionOfAnotherIncarnation_Returns409(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.CreatorPaused);
        var foreign = retirement.Correction with { Incarnation = "other" };
        retirement.Authority.Verified = foreign;

        // Act
        var error = await Record.ExceptionAsync(() => retirement.Grants.ReconcileCreatorAsync(
            ScimDeviceCreatorValues.Admin,
            foreign,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReconcileCreatorAsync_Correction_KeepsAManuallyPausedCreatorGrantHidden(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.CreatorPaused);
        retirement.Authority.Verified = retirement.Correction;

        // Act
        await retirement.Grants.ReconcileCreatorAsync(
            ScimDeviceCreatorValues.Admin,
            retirement.Correction,
            TestCancellationToken);

        // Assert
        Assert.Null(
            await retirement.Store.GetAsync(
                ScimDeviceCreatorValues.Peer,
                retirement.Type,
                retirement.Id,
                TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ChangeAsync_CreatorResumesAfterTheCorrection_ShowsTheDeviceToThePeer(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.Corrected);

        // Act
        await retirement.ManageAsync(
            ScimDeviceCreatorValues.Owner,
            ScimDeviceDelegatedOperations.Read | ScimDeviceDelegatedOperations.Patch);

        // Assert
        Assert.NotNull(
            await retirement.Store.GetAsync(
                ScimDeviceCreatorValues.Peer,
                retirement.Type,
                retirement.Id,
                TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ChangeAsync_CreatorResumesAfterTheCorrection_LeavesTheDeviceAndItsJournalUntouched(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.Corrected);

        // Act
        var revision = await retirement.ManageAsync(
            ScimDeviceCreatorValues.Owner,
            ScimDeviceDelegatedOperations.Read | ScimDeviceDelegatedOperations.Patch);

        // Assert
        var device = await retirement.Store.GetAsync(
            ScimDeviceCreatorValues.Owner,
            retirement.Type,
            retirement.Id,
            TestCancellationToken);

        Assert.NotNull(device);
        Assert.Equal(retirement.ResourceRevision, device.Revision);
        Assert.Equal(
            1,
            await retirement
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(TestCancellationToken));

        Assert.Equal(
            Text(revision),
            await retirement.Grants.GetAsync(ScimDeviceCreatorValues.Peer, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_PeerAfterTheCorrection_Returns404BecauseTheWithdrawnReplaceStaysWithdrawn(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.CreatorResumed);

        // Act
        var error = await Record.ExceptionAsync(() => retirement.ReplaceAsync(
            retirement.Store,
            ScimDeviceCreatorValues.Peer));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task GetAsync_FreshScopeAfterTheCorrection_ShowsTheDeviceToThePeer(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.CreatorResumed);

        // Act
        var device = await retirement.Current.GetAsync(
            ScimDeviceCreatorValues.Peer,
            retirement.Type,
            retirement.Id,
            TestCancellationToken);

        // Assert
        Assert.NotNull(device);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task GetAsync_SameActorOfAnotherTenant_ReturnsNull(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.CreatorResumed);
        var foreign = new ScimProvisioningScope("foreign", "idp", "peer");

        // Act
        var device = await retirement.Current.GetAsync(foreign, retirement.Type, retirement.Id, TestCancellationToken);

        // Assert
        Assert.Null(device);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchAsync_PeerAfterTheCorrection_AdvancesTheDeviceRevision(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.CreatorResumed);

        // Act
        var changed = await retirement.PatchAsync();

        // Assert
        Assert.Equal(retirement.ResourceRevision + 1, changed.Revision);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_AdministrativeReplaceAfterThePatch_AdvancesTheDeviceRevision(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.AdministrativeReplace);

        // Act
        var replaced = await retirement.ReplaceAsync(retirement.Current, ScimDeviceCreatorValues.Peer);

        // Assert
        Assert.Equal(retirement.PatchedRevision + 1, replaced.Revision);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task GetAsync_TwoAdministrativeBases_ShowsTheDeviceToTheNamedActor(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.BasesGranted);

        // Act
        var device = await retirement.Current.GetAsync(
            ScimDeviceCreatorValues.Retirement.Other,
            retirement.Type,
            retirement.Id,
            TestCancellationToken);

        // Assert
        Assert.NotNull(device);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task GetAsync_ReadBasisWithdrawnWhileTheReplaceBasisRemains_ReturnsNull(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.ReadBasisWithdrawn);

        // Act
        var device = await retirement.Current.GetAsync(
            ScimDeviceCreatorValues.Retirement.Other,
            retirement.Type,
            retirement.Id,
            TestCancellationToken);

        // Assert
        Assert.Null(device);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReplaceAsync_ReplaceBasisRemainsAfterTheReadBasisIsWithdrawn_ReplacesTheDevice(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.ReadBasisWithdrawn);

        // Act
        var replaced = await retirement.ReplaceAsync(retirement.Current, ScimDeviceCreatorValues.Retirement.Other);

        // Assert
        Assert.NotNull(replaced);
    }
}
