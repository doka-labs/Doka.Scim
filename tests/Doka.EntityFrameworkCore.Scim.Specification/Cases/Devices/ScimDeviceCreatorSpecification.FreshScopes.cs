namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceCreatorSpecification<TServer>
{
    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ChangeAsync_ReadGrantedInAFreshNontrackingScope_PersistsTheFirstRevisionAndShowsTheDevice(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);

        // Act
        var revision = await fresh.ChangeAsync(0, ScimDeviceDelegatedOperations.Read);

        // Assert
        Assert.Equal(1, revision);
        Assert.Equal(new GrantView("1", true, 1), await fresh.ObserveAsync());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ChangeAsync_GrantPausedInAFreshNontrackingScope_HidesTheDevice(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);
        await fresh.ArrangeAsync(FreshStage.Granted);

        // Act
        var revision = await fresh.ChangeAsync(1, ScimDeviceDelegatedOperations.Read, paused: true);

        // Assert
        Assert.Equal(2, revision);
        Assert.Equal(new GrantView("2", false, 2), await fresh.ObserveAsync());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ChangeAsync_GrantResumedInAFreshNontrackingScope_ShowsTheDevice(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);
        await fresh.ArrangeAsync(FreshStage.Paused);

        // Act
        var revision = await fresh.ChangeAsync(2, ScimDeviceDelegatedOperations.Read);

        // Assert
        Assert.Equal(3, revision);
        Assert.Equal(new GrantView("3", true, 3), await fresh.ObserveAsync());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ReconcileCreatorAsync_AuthorizationLostOnTheSecondRecheck_Returns404AndKeepsTheGrant(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);
        await fresh.ArrangeAsync(FreshStage.Resumed);
        fresh.Authority.RechecksRemaining = 2;

        // Act
        var error =
            await Record.ExceptionAsync(() => fresh.ReconcileAsync(ScimDeviceCreatorValues.FreshScopes.Decision));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(new GrantView("3", true, 3), await fresh.ObserveAsync());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ReconcileCreatorAsync_RetirementInAFreshNontrackingScope_HidesTheCreatorGrant(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);
        await fresh.ArrangeAsync(FreshStage.RetirementRechecked);
        fresh.Authority.RechecksRemaining = int.MaxValue;

        // Act
        await fresh.ReconcileAsync(ScimDeviceCreatorValues.FreshScopes.Decision);

        // Assert
        Assert.Equal(new GrantView("4", false, 4), await fresh.ObserveAsync());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ReconcileCreatorAsync_CorrectionInAFreshNontrackingScope_RestoresTheCreatorGrant(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);
        await fresh.ArrangeAsync(FreshStage.Retired);

        // Act
        await fresh.ReconcileAsync(ScimDeviceCreatorValues.FreshScopes.Correction);

        // Assert
        Assert.Equal(new GrantView("5", true, 5), await fresh.ObserveAsync());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ChangeAsync_ReadWithdrawnInAFreshNontrackingScope_HidesTheDevice(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);
        await fresh.ArrangeAsync(FreshStage.Corrected);

        // Act
        var revision = await fresh.ChangeAsync(5, ScimDeviceDelegatedOperations.None);

        // Assert
        Assert.Equal(6, revision);
        Assert.Equal(new GrantView("6", false, 6), await fresh.ObserveAsync());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ChangeAsync_GrantAuthorityLostOnTheRecheck_Returns404AndKeepsTheGrant(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);
        await fresh.ArrangeAsync(FreshStage.Withdrawn);
        fresh.Authority.GrantChecksRemaining = 1;

        // Act
        var error = await Record.ExceptionAsync(() => fresh.ChangeAsync(6, ScimDeviceDelegatedOperations.Read));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(new GrantView("6", false, 6), await fresh.ObserveAsync());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking, false)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution, true)]
    public async Task ChangeAdministrativeBasisAsync_BasisAuthorityLostOnTheRecheck_Returns404AndKeepsTheGrant(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking,
        bool endpoint
    )
    {
        // Arrange
        await using var fresh = await FreshScopes.StartAsync(Server, databaseLevel, efLevel, tracking, endpoint);
        await fresh.ArrangeAsync(FreshStage.GrantDenied);
        fresh.Authority.BasisChecksRemaining = 1;

        // Act
        var error = await Record.ExceptionAsync(fresh.NameMaintenanceAsync);

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(new GrantView("6", false, 6), await fresh.ObserveAsync());
    }

    private enum FreshStage
    {
        Created,
        Granted,
        Paused,
        Resumed,
        RetirementRechecked,
        Retired,
        Corrected,
        Withdrawn,
        GrantDenied,
    }

    /// <summary>The grant revision the peer sees, whether the peer can read the device, and the change rows.</summary>

    // WHY: The cases compare the record as a whole, so only its equality reads the properties.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record GrantView(
        string Revision,
        bool Visible,
        long Changes
    );

    /// <summary>
    /// A device of the owner whose grants for the peer are changed and observed only in fresh host scopes that do
    /// not track queries.
    /// </summary>
    private sealed class FreshScopes : IAsyncDisposable
    {
        private readonly DeviceRig _rig;
        private FreshStage _stage = FreshStage.Created;

        private FreshScopes(
            DeviceRig rig,
            bool endpoint
        )
        {
            _rig = rig;
            Type = DeviceType(endpoint);
        }

        internal Authority Authority => _rig.Authority;

        private ScimResourceTypeDefinition Type { get; }

        private string Id { get; set; } = string.Empty;

        public ValueTask DisposeAsync() => _rig.DisposeAsync();

        internal static async Task<FreshScopes> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            QueryTrackingBehavior tracking,
            bool endpoint
        )
        {
            var rig = await DeviceRig.StartAsync(server, databaseLevel, efLevel, "Read_", tracking);
            var fresh = new FreshScopes(rig, endpoint);
            await using var initial = rig.Provider.CreateAsyncScope();
            var resource = await initial
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    ScimDeviceCreatorValues.Owner,
                    fresh.Type,
                    DeviceInput(fresh.Type, endpoint, "observer"),
                    TestCancellationToken);

            fresh.Id = IdOf(resource);

            return fresh;
        }

        /// <summary>Moves the grants through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            FreshStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        internal async Task<long> ChangeAsync(
            long revision,
            ScimDeviceDelegatedOperations rights,
            bool paused = false
        )
        {
            await using var write = _rig.Provider.CreateAsyncScope();

            return await write
                .ServiceProvider
                .GetRequiredService<ScimDeviceAdministration<Host>>()
                .ChangeAsync(
                    ScimDeviceCreatorValues.Owner,
                    Type,
                    Id,
                    ScimDeviceCreatorValues.Peer.ActorId,
                    rights,
                    paused,
                    revision,
                    "authorized",
                    "v1",
                    TestCancellationToken);
        }

        internal async Task ReconcileAsync(
            ScimDeviceCreatorDecision movement
        )
        {
            Authority.Verified = movement;
            await using var write = _rig.Provider.CreateAsyncScope();
            await write
                .ServiceProvider
                .GetRequiredService<ScimDeviceAdministration<Host>>()
                .ReconcileCreatorAsync(ScimDeviceCreatorValues.Admin, movement, TestCancellationToken);
        }

        internal async Task NameMaintenanceAsync()
        {
            await using var write = _rig.Provider.CreateAsyncScope();
            await write
                .ServiceProvider
                .GetRequiredService<ScimDeviceAdministration<Host>>()
                .ChangeAdministrativeBasisAsync(
                    ScimDeviceCreatorValues.Admin,
                    Type,
                    Id,
                    ScimDeviceCreatorValues.Peer.ActorId,
                    "maintenance",
                    ScimDeviceDelegatedOperations.Read,
                    false,
                    6,
                    "authorized",
                    "v1",
                    TestCancellationToken);
        }

        internal async Task<GrantView> ObserveAsync()
        {
            await using var read = _rig.Provider.CreateAsyncScope();
            var revision = await read
                .ServiceProvider
                .GetRequiredService<ScimDeviceAdministration<Host>>()
                .GetAsync(ScimDeviceCreatorValues.Peer, TestCancellationToken);

            var resource = await read
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(ScimDeviceCreatorValues.Peer, Type, Id, TestCancellationToken);

            var changes = await read
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimDeviceGrantChange>()
                .LongCountAsync(TestCancellationToken);

            return new GrantView(revision, resource is not null, changes);
        }

        // WHY: The grant revisions chain from stage to stage, and the denied stages leave the authority counters the
        // next stage starts from.
        private async Task EnterAsync(
            FreshStage stage
        )
        {
            switch (stage)
            {
                case FreshStage.Granted:
                    await ChangeAsync(0, ScimDeviceDelegatedOperations.Read);
                    break;
                case FreshStage.Paused:
                    await ChangeAsync(1, ScimDeviceDelegatedOperations.Read, paused: true);
                    break;
                case FreshStage.Resumed:
                    await ChangeAsync(2, ScimDeviceDelegatedOperations.Read);
                    break;
                case FreshStage.RetirementRechecked:
                    Authority.RechecksRemaining = 2;
                    _ = await Record.ExceptionAsync(() => ReconcileAsync(ScimDeviceCreatorValues.FreshScopes.Decision));
                    break;
                case FreshStage.Retired:
                    Authority.RechecksRemaining = int.MaxValue;
                    await ReconcileAsync(ScimDeviceCreatorValues.FreshScopes.Decision);
                    break;
                case FreshStage.Corrected:
                    await ReconcileAsync(ScimDeviceCreatorValues.FreshScopes.Correction);
                    break;
                case FreshStage.Withdrawn:
                    await ChangeAsync(5, ScimDeviceDelegatedOperations.None);
                    break;
                case FreshStage.GrantDenied:
                    Authority.GrantChecksRemaining = 1;
                    _ = await Record.ExceptionAsync(() => ChangeAsync(6, ScimDeviceDelegatedOperations.Read));
                    break;
                case FreshStage.Created:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }
}
