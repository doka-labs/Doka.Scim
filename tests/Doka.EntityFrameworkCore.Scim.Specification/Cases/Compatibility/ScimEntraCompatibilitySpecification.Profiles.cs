using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimEntraLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEntraCompatibilitySpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task IsActiveAsync_ReactivatedBinding_ReturnsTrue(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();

        // Act
        var active = await lab.ProfilesAsync(profiles => profiles.IsActiveAsync(Lab.Admin, "entra", cancellationToken));

        // Assert
        Assert.True(active);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll, "tenant", "idp", "another")]
    [DatabaseLines(QueryTrackingBehavior.TrackAll, "tenant", "other", "entra")]
    [DatabaseLines(QueryTrackingBehavior.TrackAll, "other", "idp", "entra")]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, "tenant", "idp", "another")]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, "tenant", "other", "entra")]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, "other", "idp", "entra")]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "tenant", "idp", "another")]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "tenant", "other", "entra")]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, "other", "idp", "entra")]
    public async Task IsActiveAsync_OtherBindingOrInventory_ReturnsFalse(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        string tenant,
        string source,
        string binding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();
        var scope = new ScimProvisioningScope(tenant, source, "administrator");

        // Act
        var active = await lab.ProfilesAsync(profiles => profiles.IsActiveAsync(scope, binding, cancellationToken));

        // Assert
        Assert.False(active);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task GetRevisionAsync_ReactivatedBinding_ReturnsTheRevisionOfEveryChange(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();

        // Act
        var revision =
            await lab.ProfilesAsync(profiles => profiles.GetRevisionAsync(Lab.Admin, "entra", cancellationToken));

        // Assert
        Assert.Equal(7, revision);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task IsActiveAsync_UnauthorizedAdministrator_Returns403(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();
        var unauthorized = new ScimProvisioningScope("tenant", "idp", "foreign-admin");

        // Act
        var error = await Record.ExceptionAsync(()
            => lab.ProfilesAsync(profiles => profiles.IsActiveAsync(unauthorized, "entra", cancellationToken)));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task GetRevisionAsync_UnauthorizedAdministrator_Returns403(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();
        var unauthorized = new ScimProvisioningScope("tenant", "idp", "foreign-admin");

        // Act
        var error = await Record.ExceptionAsync(()
            => lab.ProfilesAsync(profiles => profiles.GetRevisionAsync(unauthorized, "entra", cancellationToken)));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_StaleRevision_Returns412(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();

        // Act
        var error = await Record.ExceptionAsync(()
            => lab.ProfilesAsync(profiles => profiles.ChangeAsync(Lab.Admin, "entra", 6, false, cancellationToken)));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task IsActiveAsync_ManagementRevokedAfterTheQuery_Returns403(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();
        var authority = lab.ProfileAuthority;
        lab.Log.AfterCommand = () => authority.AllowsManagement = false;

        // Act
        var error = await Record.ExceptionAsync(()
            => lab.ProfilesAsync(profiles => profiles.IsActiveAsync(Lab.Admin, "entra", cancellationToken)));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task GetRevisionAsync_ManagementRevokedAfterTheQuery_Returns403(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();
        var authority = lab.ProfileAuthority;
        lab.Log.AfterCommand = () => authority.AllowsManagement = false;

        // Act
        var error = await Record.ExceptionAsync(()
            => lab.ProfilesAsync(profiles => profiles.GetRevisionAsync(Lab.Admin, "entra", cancellationToken)));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_ManagementRevokedWhileTheChangeIsHeld_Returns403(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();
        lab.Gate.Arm();
        var pending = lab.ChangeAsync(Lab.Admin, "entra", 7, false);
        await lab.Gate.CheckedInventory.Task.WaitAsync(cancellationToken);

        // Act
        // WHY: The revocation must land while the change is held, so it precedes the release.
        lab.ProfileAuthority.AllowsManagement = false;
        lab.Gate.Release.TrySetResult();
        var error = await Record.ExceptionAsync(() => pending);

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.TrackAll)]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ChangeAsync_ManagementRevokedWhileTheChangeIsHeld_KeepsTheActiveRevision(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await Lab.StartAsync(Configure(database, tracking), cancellationToken);
        await lab.ArrangeReactivatedAsync();
        lab.Gate.Arm();
        var pending = lab.ChangeAsync(Lab.Admin, "entra", 7, false);
        await lab.Gate.CheckedInventory.Task.WaitAsync(cancellationToken);

        // Act
        // WHY: The revocation must land while the change is held, so it precedes the release.
        lab.ProfileAuthority.AllowsManagement = false;
        lab.Gate.Release.TrySetResult();
        _ = await Record.ExceptionAsync(() => pending);
        lab.ProfileAuthority.AllowsManagement = true;

        // Assert
        var revision =
            await lab.ProfilesAsync(profiles => profiles.GetRevisionAsync(Lab.Admin, "entra", cancellationToken));

        var active = await lab.ProfilesAsync(profiles => profiles.IsActiveAsync(Lab.Admin, "entra", cancellationToken));
        Assert.Equal((7L, true), (revision, active));
    }
}
