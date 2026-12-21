namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceCreatorSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task FindSubjectResourceIdAsync_Owner_ReturnsTheCreatedDevice(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);

        // Act
        var found = await retirement.Bindings.FindSubjectResourceIdAsync(
            ScimDeviceCreatorValues.Owner,
            "fixture",
            retirement.Type,
            TestCancellationToken);

        // Assert
        Assert.Equal(retirement.Id, found);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task FindSubjectResourceIdAsync_PeerWithoutAGrant_ReturnsNull(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);

        // Act
        var found = await retirement.Bindings.FindSubjectResourceIdAsync(
            ScimDeviceCreatorValues.Peer,
            "fixture",
            retirement.Type,
            TestCancellationToken);

        // Assert
        Assert.Null(found);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ChangeAsync_CreatorGrantsThePeer_LetsThePeerFindTheSubjectDevice(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);

        // Act
        await retirement.ManageAsync(
            ScimDeviceCreatorValues.Owner,
            ScimDeviceDelegatedOperations.Read | ScimDeviceDelegatedOperations.Replace);

        // Assert
        Assert.Equal(
            retirement.Id,
            await retirement.Bindings.FindSubjectResourceIdAsync(
                ScimDeviceCreatorValues.Peer,
                "fixture",
                retirement.Type,
                TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReconcileCreatorAsync_RetirementTheAuthorityDidNotVerify_Returns404(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.AdministrativeRead);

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
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReconcileCreatorAsync_ByThePeer_Returns404AndKeepsItsRead(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.Verified);

        // Act
        var error = await Record.ExceptionAsync(() => retirement.Grants.ReconcileCreatorAsync(
            ScimDeviceCreatorValues.Peer,
            retirement.Decision,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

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
    public async Task ReconcileCreatorAsync_AuthorizationLostOnTheRecheck_Returns404AndKeepsTheGrantRevision(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.Verified);
        retirement.Authority.RechecksRemaining = 1;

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

        Assert.Equal(
            Text(retirement.Revision),
            await retirement.Grants.GetAsync(ScimDeviceCreatorValues.Peer, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ReconcileCreatorAsync_VerifiedRetirement_AdvancesTheGrantRevisionAndKeepsTheAdministrativeRead(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.Verified);

        // Act
        await retirement.Grants.ReconcileCreatorAsync(
            ScimDeviceCreatorValues.Admin,
            retirement.Decision,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            Text(retirement.Revision + 1),
            await retirement.Grants.GetAsync(ScimDeviceCreatorValues.Peer, TestCancellationToken));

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
    public async Task ReplaceAsync_PeerAfterTheCreatorRetired_Returns404(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.Retired);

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
    public async Task ReconcileCreatorAsync_RetirementRepeated_KeepsTheGrantRevision(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.Retired);

        // Act
        await retirement.Grants.ReconcileCreatorAsync(
            ScimDeviceCreatorValues.Admin,
            retirement.Decision,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            Text(retirement.Revision),
            await retirement.Grants.GetAsync(ScimDeviceCreatorValues.Peer, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task ChangeAsync_AdministrativeReadWithdrawnAfterRetirement_HidesTheDeviceFromThePeer(
        int databaseLevel,
        int efLevel,
        bool endpoint
    )
    {
        // Arrange
        await using var retirement = await Retirement.StartAsync(Server, databaseLevel, efLevel, endpoint);
        await retirement.ArrangeAsync(RetirementStage.RetiredTwice);

        // Act
        await retirement.ManageAsync(ScimDeviceCreatorValues.Admin, ScimDeviceDelegatedOperations.None);

        // Assert
        Assert.Null(
            await retirement.Store.GetAsync(
                ScimDeviceCreatorValues.Peer,
                retirement.Type,
                retirement.Id,
                TestCancellationToken));

        Assert.Null(
            await retirement.Bindings.FindSubjectResourceIdAsync(
                ScimDeviceCreatorValues.Peer,
                "fixture",
                retirement.Type,
                TestCancellationToken));
    }
}
