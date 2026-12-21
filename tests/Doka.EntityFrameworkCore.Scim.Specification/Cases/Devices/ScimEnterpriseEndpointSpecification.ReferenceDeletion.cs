namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimEnterpriseEndpointSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task CreateAsync_DeviceReferencingApps_ReferencesEachAppUnderItsCanonicalEndpoint(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);

        // Act
        var device = await lab.ReadDeviceAsync(lab.Type, lab.Retained);

        // Assert
        Assert.Contains(
            ScimReferenceDeletionLab.References(device),
            reference => reference == "https://example.org/scim" + lab.App.Endpoint + "/" + lab.A);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_ReferencedAppThatRestrictsDeletion_Returns409(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        lab.Restrict();

        // Act
        var status = await lab.AttemptDeleteAsync();

        // Assert
        Assert.Equal(409, status);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_ReferencedAppCleanedWithoutAuthorization_Returns403(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        lab.Clean();

        // Act
        var status = await lab.AttemptDeleteAsync();

        // Assert
        Assert.Equal(403, status);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_AppThatIsTheOnlyAppOfADevice_Returns409(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        lab.Clean();
        lab.AuthorizeCleanup();

        // Act
        var status = await lab.AttemptDeleteAsync();

        // Assert
        Assert.Equal(409, status);
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_RejectedAppDeletions_KeepTheAppAndTheDeviceRevision(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);

        // Act
        // WHY: Each rejection must leave the state the next attempt starts from, so the attempts run in order.
        lab.Restrict();
        await lab.AttemptDeleteAsync();
        lab.Clean();
        await lab.AttemptDeleteAsync();
        lab.AuthorizeCleanup();
        await lab.AttemptDeleteAsync();

        // Assert
        Assert.Equal(1, (await lab.ReadDeviceAsync(lab.Type, lab.Retained)).Revision);
        Assert.NotNull(await lab.ReadAsync(lab.App, lab.A));
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_CleanupCatalogWithoutTheDeviceCollection_Returns503(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        await lab.ArrangeCleanableAsync();
        await lab.ArrangeOtherAsync();
        lab.NarrowTheCleanupCatalog();

        // Act
        var status = await lab.AttemptDeleteAsync();

        // Assert
        Assert.Equal(503, status);
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_CleanupCatalogWithoutTheDeviceCollection_KeepsTheAppAndTheOtherDevice(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        await lab.ArrangeCleanableAsync();
        await lab.ArrangeOtherAsync();
        lab.NarrowTheCleanupCatalog();

        // Act
        await lab.AttemptDeleteAsync();

        // Assert
        Assert.NotNull(await lab.ReadAsync(lab.App, lab.A));
        Assert.Equal(1, (await lab.ReadDeviceAsync(ScimReferenceDeletionLab.Standard, lab.Other)).Revision);
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_CleanupDeniedForTheSecondDevice_Returns403(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        await lab.ArrangeCleanableAsync();
        await lab.ArrangeOtherAsync();
        lab.DenyTheSecondDevice();

        // Act
        var status = await lab.AttemptDeleteAsync();

        // Assert
        Assert.Equal(403, status);
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_CleanupDeniedForTheSecondDevice_RollsBackTheFirstCorrection(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        await lab.ArrangeCleanableAsync();
        await lab.ArrangeOtherAsync();
        lab.DenyTheSecondDevice();

        // Act
        await lab.AttemptDeleteAsync();

        // Assert
        Assert.NotNull(await lab.ReadAsync(lab.App, lab.A));
        var devices = new[]
        {
            await lab.ReadDeviceAsync(lab.Type, lab.Retained),
            await lab.ReadDeviceAsync(ScimReferenceDeletionLab.Standard, lab.Other),
        };

        Assert.All(
            devices,
            device => Assert.Equal(
                (1L, true),
                (device.Revision, ScimReferenceDeletionLab
                    .Applications(device)
                    .Contains(lab.A))));

        Assert.False(await lab.HasLaterRevisionAsync(lab.Retained, lab.Other));
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_AuthorizedCleanup_Returns204AndDeletesTheApp(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        await lab.ArrangeCleanableAsync();

        // Act
        var status = await lab.AttemptDeleteAsync();

        // Assert
        Assert.Equal(204, status);
        Assert.Null(await lab.ReadAsync(lab.App, lab.A));
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_AuthorizedCleanup_RemovesTheAppFromTheDevice(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        await lab.ArrangeCleanableAsync();

        // Act
        await lab.AttemptDeleteAsync();

        // Assert
        var device = await lab.ReadDeviceAsync(lab.Type, lab.Retained);
        Assert.Equal(2, device.Revision);
        Assert.Equal([lab.B], ScimReferenceDeletionLab.Applications(device));
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_AuthorizedCleanup_RemovesTheAppFromTheDeviceOfTheOtherCollection(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        await lab.ArrangeCleanableAsync();
        await lab.ArrangeOtherAsync();

        // Act
        await lab.AttemptDeleteAsync();

        // Assert
        var device = await lab.ReadDeviceAsync(ScimReferenceDeletionLab.Standard, lab.Other);
        Assert.Equal(2, device.Revision);
        Assert.Equal([lab.B], ScimReferenceDeletionLab.Applications(device));
    }

    [Theory]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_AuthorizedCleanup_JournalsTheDeviceCorrectionAsAPatch(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool isolated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ReferenceHost.OpenAsync(database, isolated, connected: true, cancellationToken);
        await using var lab = await ScimReferenceDeletionLab.StartAsync(host.Configure, custom, cancellationToken);
        await lab.ArrangeCleanableAsync();

        // Act
        await lab.AttemptDeleteAsync();

        // Assert
        Assert.Equal("patch", await lab.ReadJournalOperationAsync(lab.Retained, 2));
    }

    /// <summary>
    /// The host options of an enterprise reference case: the engine of the test application, optionally on a
    /// connection the case opens, or with store services in an isolated internal service provider.
    /// </summary>
    private sealed class ReferenceHost : IAsyncDisposable
    {
        private readonly DbConnection? _connection;
        private readonly ScimTestDatabase _database;
        private readonly ScimIsolatedHost? _isolated;

        private ReferenceHost(
            ScimTestDatabase database,
            DbConnection? connection,
            ScimIsolatedHost? isolated
        )
        {
            _database = database;
            _connection = connection;
            _isolated = isolated;
        }

        public async ValueTask DisposeAsync()
        {
            if (_isolated is not null)
            {
                await _isolated.DisposeAsync();
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
            }
        }

        internal static async Task<ReferenceHost> OpenAsync(
            ScimTestDatabase database,
            bool isolated,
            bool connected,
            CancellationToken cancellationToken
        )
        {
            if (isolated)
            {
                return new ReferenceHost(database, null, new ScimIsolatedHost(database));
            }

            if (!connected)
            {
                return new ReferenceHost(database, null, null);
            }

            var connection = database.CreateScimConnection();
            await connection.OpenAsync(cancellationToken);

            return new ReferenceHost(database, connection, null);
        }

        internal void Configure(
            DbContextOptionsBuilder builder
        )
        {
            if (_isolated is not null)
            {
                _isolated.Configure(builder);
            }
            else if (_connection is not null)
            {
                _database.UseHost(builder, _connection);
            }
            else
            {
                _database.UseHost(builder);
            }
        }
    }
}
