namespace Doka.EntityFrameworkCore.Scim.Specification;

// WHY: A static field of the generic specification would exist once per server type; the binding of the seeded
// contributions is one value for the whole run.
file static class DeviceDeletePolicyBinding
{
    internal static readonly Guid Id = Guid.NewGuid();
}

public abstract partial class ScimDeviceDeletePolicySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimDeviceDeletePolicySpecification(
        TServer server
    ) : base(server) { }

    private static ScimDeviceDeleteTarget Route => new("tenant", "idp", "network", "gateway", "members", 4);
    private static ScimProvisioningScope OwnerScope => new("tenant", "idp", "agent");

    private static Guid BindingId => DeviceDeletePolicyBinding.Id;
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines(false, false, "device-local-withdrawal")]
    [DatabaseLines(false, true, "device-no-further-effect")]
    [DatabaseLines(true, false, "device-local-withdrawal")]
    [DatabaseLines(true, true, "device-no-further-effect")]
    public async Task DeleteAsync_DeviceWithALocalOrSharedMapping_WithdrawsOnlyTheOwnedContributionWithItsPolicyProof(
        int databaseLevel,
        int efLevel,
        bool shared,
        bool noOwned,
        string proofKind
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var test = await Fixture.StartAsync(database, shared, new Policy(), null);
        var id = await test.CreateAsync();
        await test.SeedAsync(id, noOwned);

        // Act
        await test.Service.DeleteAsync(OwnerScope, ScimDeviceResourceTypes.Device, id, null, TestCancellationToken);

        // Assert
        Assert.Null(await test.Service.GetAsync(OwnerScope, ScimDeviceResourceTypes.Device, id, TestCancellationToken));
        Assert.Equal(
            ["foreign", "local"],
            await test
                .Db
                .Set<Contribution>()
                .AsNoTracking()
                .OrderBy(row => row.Owner)
                .Select(row => row.Owner)
                .ToArrayAsync(TestCancellationToken));

        var entry = await test.JournalAsync(id);
        var proof = Assert.Single(MappingLinks(entry));
        Assert.Equal(proofKind, proof.Kind);
        Assert.NotEqual(Guid.Empty, Guid.ParseExact(proof.EvidenceId, "N"));
        Assert.Equal("network", proof.Service);
        Assert.Equal(7, proof.BindingRevision);
        Assert.Equal(
            entry.OperationId,
            (await test
                .Db
                .Set<Receipt>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken)).Operation);

        Assert.Empty(
            await test
                .Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines("Sensor", "/Sensors")]
    [DatabaseLines("Device", "/Sensors")]
    [DatabaseLines("device", "/Devices")]
    public async Task DeleteAsync_AnotherCollectionUsingTheDeviceSchema_IsNotClaimedByTheDefaultWithdrawalPolicy(
        int databaseLevel,
        int efLevel,
        string name,
        string endpoint
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var standard = ScimDeviceResourceTypes.Device;
        var sensor = new ScimResourceTypeDefinition(name, endpoint, standard.BaseSchema, standard.Extensions);
        await using var test = await Fixture.StartAsync(database, false, new Policy { External = true }, null);
        var id = await test.CreateAsync(sensor);

        // Act
        await test.Service.DeleteAsync(OwnerScope, sensor, id, null, TestCancellationToken);

        // Assert
        var evidence = Assert.Single(MappingLinks(await test.JournalAsync(id)));
        Assert.Equal("device-unassessed", evidence.Kind);
        Assert.False(
            await test
                .Db
                .Set<ScimDeliveryMessage>()
                .AnyAsync(TestCancellationToken));

        Assert.False(
            await test
                .Db
                .Set<Receipt>()
                .AnyAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, true)]
    public async Task DeleteAsync_ExplicitCollectionRoute_StagesTheWithdrawalUnderTheCollectionIdentity(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var collection = new ExplicitCollection(custom);
        await using var test = await Fixture.StartAsync(
            database,
            shared,
            collection.Policy,
            collection.Receiver,
            route: collection.DeleteRoute);

        var id = await test.CreateAsync(collection.Type);

        // Act
        await test.Service.DeleteAsync(OwnerScope, collection.Type, id, null, TestCancellationToken);

        // Assert
        Assert.Equal(
            collection.DeleteRoute,
            Assert.Single(collection.Policy.Seen)
                .Target);

        var work = await test
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal(collection.Type.Name, work.ResourceType);
        Assert.Equal(
            ScimDeliveryRoute.CollectionKeyFor(
                collection.Type.Name,
                collection.Type.Endpoint,
                collection.Type.BaseSchema.Id),
            work.CollectionKey);
    }

    [Theory]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, false)]
    [DatabaseLines(true, true)]
    public async Task DispatchAsync_WithdrawalOfAnExplicitCollection_DeliversItsIdentityToTheBackend(
        int databaseLevel,
        int efLevel,
        bool custom,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var collection = new ExplicitCollection(custom);
        await using var test = await Fixture.StartAsync(
            database,
            shared,
            collection.Policy,
            collection.Receiver,
            route: collection.DeleteRoute);

        var id = await test.CreateAsync(collection.Type);
        await test.Service.DeleteAsync(OwnerScope, collection.Type, id, null, TestCancellationToken);
        var work = await test
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        using var fresh = test.Container.CreateScope();
        var registration = fresh.ServiceProvider.GetRequiredService<IScimDeliveryRegistration>();

        // Act
        var progress = await registration
            .Resolve(fresh.ServiceProvider)
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        var job = Assert.Single(collection.Receiver.Seen);
        var type = collection.Type;
        Assert.Equal(
            (OwnerScope.TenantId, OwnerScope.SourceId, id, type.Name, type.Endpoint, type.BaseSchema.Id),
            (job.Operation.Tenant, job.Operation.Source, job.Operation.ResourceId, job.Operation.ResourceType,
                job.ResourceEndpoint, job.SchemaId));

        Assert.Equal(work.Id, job.Operation.MessageId);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ForeignCollectionEvidence_BlocksWithoutAskingTheBackend(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var receiver = new RecordingBackend();
        await using var test = await Fixture.StartAsync(database, false, new Policy { External = true }, receiver);
        var id = await test.CreateAsync();
        await test.Service.DeleteAsync(OwnerScope, ScimDeviceResourceTypes.Device, id, null, TestCancellationToken);
        var key = ScimDeliveryRoute.CollectionKeyFor("Device", "/OtherDevices", ScimDeviceSchemas.Device.Id);

        await test
            .Db
            .Set<ScimDeliveryMessage>()
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.CollectionKey, key), TestCancellationToken);

        using var fresh = test.Container.CreateScope();
        var registration = fresh.ServiceProvider.GetRequiredService<IScimDeliveryRegistration>();

        // Act
        var progress = await registration
            .Resolve(fresh.ServiceProvider)
            .DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Empty(receiver.Seen);
        Assert.Equal(0, receiver.Authorizations);
        var work = await test
            .Db
            .Set<ScimDeliveryMessage>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        Assert.Equal("collection-evidence-unavailable", work.OutcomeReason);
        Assert.Null(work.EvidenceId);
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_WithoutADeletePolicy_RecordsOnlyAnUnassessedJournalEntry(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var test = await Fixture.StartAsync(database, false, null, null);
        var id = await test.CreateAsync();

        // Act
        await test.Service.DeleteAsync(OwnerScope, ScimDeviceResourceTypes.Device, id, null, TestCancellationToken);

        // Assert
        var journal = await test.JournalAsync(id);
        var link = Assert.Single(MappingLinks(journal));
        Assert.Equal("device-unassessed", link.Kind);
        Assert.Equal(journal.OperationId, link.EvidenceId);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task DeleteAsync_PolicyProofForAnotherDevice_ThrowsAndRollsBackResourceContributionsAndReceipt(
        int databaseLevel,
        int efLevel,
        bool shared
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var test = await Fixture.StartAsync(database, shared, new Policy { Invalid = true }, null);
        var id = await test.CreateAsync();
        await test.SeedAsync(id, false);

        // Act
        var failure = await Record.ExceptionAsync(() => test.Service.DeleteAsync(
            OwnerScope,
            ScimDeviceResourceTypes.Device,
            id,
            null,
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        using var fresh = test.Container.CreateScope();
        var db = fresh.ServiceProvider.GetRequiredService<Store>();
        Assert.Equal(
            3,
            await db
                .Set<Contribution>()
                .CountAsync(TestCancellationToken));

        Assert.Empty(
            await db
                .Set<Receipt>()
                .ToListAsync(TestCancellationToken));

        Assert.Equal(
            0,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.Operation == "delete", TestCancellationToken));

        Assert.NotNull(
            await fresh
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(OwnerScope, ScimDeviceResourceTypes.Device, id, TestCancellationToken));
    }

    [Theory]
    [DatabaseLines(0, ScimDeliveryProgress.Confirmed)]
    [DatabaseLines(1, ScimDeliveryProgress.Confirmed)]
    [DatabaseLines(2, ScimDeliveryProgress.Idle)]
    public async Task DispatchAsync_OrdinaryDeliveryWithTheSameNames_ConfirmsItsOwnMessagesAndThenIdles(
        int databaseLevel,
        int efLevel,
        int earlierDispatches,
        ScimDeliveryProgress expected
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var test = await Fixture.StartAsync(
            database,
            false,
            new Policy { External = true },
            null,
            ordinary: true);

        var id = await test.CreateAsync();
        await test.Service.DeleteAsync(OwnerScope, ScimDeviceResourceTypes.Device, id, null, TestCancellationToken);
        var ordinary = OrdinaryDispatcher(test);
        for (var dispatch = 0; dispatch < earlierDispatches; dispatch++)
        {
            RequireOutcome(ScimDeliveryProgress.Confirmed, await ordinary.DispatchAsync(TestCancellationToken));
        }

        // Act
        var result = await ordinary.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OrdinaryDeliveryWithTheSameNames_LeavesTheBackendWithdrawalPending(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var test = await Fixture.StartAsync(
            database,
            false,
            new Policy { External = true },
            null,
            ordinary: true);

        var id = await test.CreateAsync();
        await test.Service.DeleteAsync(OwnerScope, ScimDeviceResourceTypes.Device, id, null, TestCancellationToken);
        var ordinary = OrdinaryDispatcher(test);
        RequireOutcome(ScimDeliveryProgress.Confirmed, await ordinary.DispatchAsync(TestCancellationToken));
        RequireOutcome(ScimDeliveryProgress.Confirmed, await ordinary.DispatchAsync(TestCancellationToken));

        // Act
        await ordinary.DispatchAsync(TestCancellationToken);

        // Assert
        var pending = Assert.Single(
            await test
                .Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .Where(row => row.State == ScimDeliveryState.Pending)
                .ToListAsync(TestCancellationToken));

        Assert.Contains("binding", Assert.IsType<string>(pending.Payload, exactMatch: false), StringComparison.Ordinal);
        Assert.Null(pending.EvidenceId);
    }

    private static ScimJournalMappingLink[] MappingLinks(
        ScimJournalEntry entry
    ) => Assert.IsType<ScimJournalMappingLink[]>(
        JsonSerializer.Deserialize<ScimJournalMappingLink[]>(
            Assert.IsType<string>(entry.MappingLinks, exactMatch: false)),
        exactMatch: false);

    private static IScimDeliveryDispatcher OrdinaryDispatcher(
        Fixture test
    ) => test
        .Services
        .GetServices<IScimDeliveryRegistration>()
        .Last()
        .Resolve(test.Services);

    /// <summary>Throws when an arranged step did not end with the expected outcome.</summary>
    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                "The arranged step ended with " + actual + " instead of " + expected + ".");
        }
    }

    /// <summary>
    /// The Device type or a custom Sensor collection with the device schema, its explicit withdrawal route, an
    /// external policy and a recording backend.
    /// </summary>
    private sealed class ExplicitCollection
    {
        internal ExplicitCollection(
            bool custom
        )
        {
            var standard = ScimDeviceResourceTypes.Device;
            Type = custom
                ? new ScimResourceTypeDefinition("Sensor", "/Sensors", standard.BaseSchema, standard.Extensions)
                : standard;

            DeleteRoute = ScimDeviceDeleteTarget.ForCollection(
                Type,
                Route.Tenant,
                Route.Source,
                Route.Service,
                Route.Target,
                Route.Mapping,
                Route.Generation);
        }

        internal ScimResourceTypeDefinition Type { get; }

        internal ScimDeviceDeleteTarget DeleteRoute { get; }

        internal Policy Policy { get; } = new() { External = true };

        internal RecordingBackend Receiver { get; } = new();
    }
}
