using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    [Theory]
    [InlineData("only-on-primary")]
    [InlineData("ambiguous")]
    public async Task CreateAsync_SourceWithoutExactlyOneOwnerRouteOnTheWritingStore_Returns503AndStoresNothing(
        string source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await SharedInventoryJourney.ArrangeAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.CreateOnSecondaryAsync(source, cancellationToken));
        var resources = await journey
            .Secondary
            .Set<ScimResourceRecord>()
            .AnyAsync(cancellationToken);

        var transfers = await journey
            .Secondary
            .Set<ScimFdoTransferRecord>()
            .AnyAsync(cancellationToken);

        var messages = await journey
            .Secondary
            .Set<ScimDeliveryMessage>()
            .AnyAsync(cancellationToken);

        var journal = await journey
            .Secondary
            .Set<ScimJournalEntry>()
            .AnyAsync(cancellationToken);

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, denied.Status);
        Assert.False(resources);
        Assert.False(transfers);
        Assert.False(messages);
        Assert.False(journal);
    }

    [Fact]
    public async Task CreateAsync_SameSourceOnTwoStores_StagesEachVoucherForTheOwnerOfItsStoreWithoutDeliveringIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await SharedInventoryJourney.ArrangeAsync(cancellationToken);
        await journey.RefuseUnroutedSourcesAsync(cancellationToken);

        // Act
        var (one, two) = await journey.CreateOnBothStoresAsync(cancellationToken);
        var primaryTransfer = await SingleTransferAsync(journey.Primary, cancellationToken);
        var secondaryTransfer = await SingleTransferAsync(journey.Secondary, cancellationToken);

        // Assert
        Assert.NotEqual(one, two);
        Assert.Equal(("first-owner", one), (primaryTransfer.Owner, primaryTransfer.ResourceId));
        Assert.Equal(("second-owner", two), (secondaryTransfer.Owner, secondaryTransfer.ResourceId));
        Assert.Empty(journey.Owner.Received);
    }

    [Fact]
    public async Task DispatchAsync_VouchersStagedOnTwoStores_DeliversEachToItsOwnerAndErasesBothTransferCopies()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await SharedInventoryJourney.ArrangeAsync(cancellationToken);
        await journey.RefuseUnroutedSourcesAsync(cancellationToken);
        var (one, two) = await journey.CreateOnBothStoresAsync(cancellationToken);

        // Act
        await journey.DispatchAllAsync(cancellationToken);
        var primaryTransfer = await SingleTransferAsync(journey.Primary, cancellationToken);
        var secondaryTransfer = await SingleTransferAsync(journey.Secondary, cancellationToken);

        // Assert
        Assert.Equal((one, FirstVoucher), journey.Owner.Received["first-owner"]);
        Assert.Equal((two, SecondVoucher), journey.Owner.Received["second-owner"]);
        Assert.Equal(2, journey.Owner.Received.Count);
        Assert.Null(primaryTransfer.Envelope);
        Assert.Null(secondaryTransfer.Envelope);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateAsync_HostVoucherProcessorDeniesTheVoucher_Returns503AfterOneCallAndStoresNothing(
        bool overrideFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var processor = new DenyingProcessor();
        await using var host = await ProcessorHost.StartAsync(processor, overrideFirst, cancellationToken);
        var db = host.Db;
        var writer = host.Writer;

        // Act
        var error = await Record.ExceptionAsync(() => writer.CreateAsync(
            s_scope,
            s_type,
            Body(Fdo, new { fdoVoucher = FirstVoucher }),
            cancellationToken));

        var resources = await db
            .Set<ScimResourceRecord>()
            .AnyAsync(cancellationToken);

        var transfers = await db
            .Set<ScimFdoTransferRecord>()
            .AnyAsync(cancellationToken);

        var messages = await db
            .Set<ScimDeliveryMessage>()
            .AnyAsync(cancellationToken);

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, denied.Status);
        Assert.Equal(1, processor.Calls);
        Assert.False(resources);
        Assert.False(transfers);
        Assert.False(messages);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateAsync_HostVoucherProcessorAcceptsTheVoucher_StoresTheDeviceWithTheHostEffect(
        bool overrideFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var processor = new AcceptingProcessor();
        await using var host = await ProcessorHost.StartAsync(processor, overrideFirst, cancellationToken);

        // Act
        var created = await host.Writer.CreateAsync(
            s_scope,
            s_type,
            Body(Fdo, new { fdoVoucher = FirstVoucher }),
            cancellationToken);

        // Assert
        host.Db.ChangeTracker.Clear();
        var id = ScimSqliteInventory.IdOf(created);
        Assert.Equal([FirstVoucher], processor.Vouchers);
        Assert.Equal(
            id,
            (await host
                .Db
                .Set<VoucherImport>()
                .AsNoTracking()
                .SingleAsync(cancellationToken)).DeviceId);

        var stored = await host.Writer.GetAsync(s_scope, s_type, id, cancellationToken);
        Assert.NotNull(stored);
        Assert.DoesNotContain("fdoVoucher", stored.Resource.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.False(
            await host
                .Db
                .Set<ScimFdoTransferRecord>()
                .AnyAsync(cancellationToken));
    }

    private static Task<ScimFdoTransferRecord> SingleTransferAsync(
        DbContext db,
        CancellationToken cancellationToken
    ) => db
        .Set<ScimFdoTransferRecord>()
        .AsNoTracking()
        .SingleAsync(cancellationToken);

    private sealed class SharedInventoryJourney : IAsyncDisposable
    {
        private readonly ServiceProvider _container;
        private readonly SqliteConnection _first;
        private readonly AsyncServiceScope _lifetime;
        private readonly SqliteConnection _second;

        private SharedInventoryJourney(
            SqliteConnection first,
            SqliteConnection second
        )
        {
            _first = first;
            _second = second;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IDataProtectionProvider>(new ScimReplaceableKeyRing());
            services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
            services.AddSingleton<IScimFdoTransferProtection, ScimFdoTransferProtection>();
            services.AddDbContext<PrimaryStore>(o => o.UseSqlite(first, sqlite => sqlite.UseScim()));
            services.AddScoped<PrimaryStore>(p
                => new RuntimePrimaryStore(p.GetRequiredService<DbContextOptions<PrimaryStore>>()));

            services.AddDbContext<SecondaryStore>(o => o.UseSqlite(second, sqlite => sqlite.UseScim()));
            services.AddScimResourceStore<PrimaryStore>();
            services.AddScimResourceStore<SecondaryStore>();
            services.AddSingleton<BoundOwner>();
            services.AddScimFdoOwner<PrimaryStore, BoundOwner>(
                new ScimFdoOwnerRoute("tenant", "network", "first-owner", "handoff", 1));

            services.AddScimFdoOwner<SecondaryStore, BoundOwner>(
                new ScimFdoOwnerRoute("tenant", "network", "second-owner", "handoff", 1));

            services.AddScimFdoOwner<PrimaryStore, BoundOwner>(
                new ScimFdoOwnerRoute("tenant", "only-on-primary", "first-owner", "handoff", 1));

            services.AddScimFdoOwner<SecondaryStore, BoundOwner>(
                new ScimFdoOwnerRoute("tenant", "ambiguous", "second-owner", "mapping-a", 1));

            services.AddScimFdoOwner<SecondaryStore, BoundOwner>(
                new ScimFdoOwnerRoute("tenant", "ambiguous", "secondary-other-owner", "mapping-b", 1));

            _container = services.BuildServiceProvider();
            _lifetime = _container.CreateAsyncScope();
            Primary = _lifetime.ServiceProvider.GetRequiredService<PrimaryStore>();
            Secondary = _lifetime.ServiceProvider.GetRequiredService<SecondaryStore>();
            Owner = _lifetime.ServiceProvider.GetRequiredService<BoundOwner>();
        }

        internal DbContext Primary { get; }
        internal DbContext Secondary { get; }
        internal BoundOwner Owner { get; }

        public async ValueTask DisposeAsync()
        {
            await _lifetime.DisposeAsync();
            await _container.DisposeAsync();
            await _second.DisposeAsync();
            await _first.DisposeAsync();
        }

        internal static async Task<SharedInventoryJourney> ArrangeAsync(
            CancellationToken cancellationToken
        )
        {
            var first = new SqliteConnection("Data Source=:memory:");
            var second = new SqliteConnection("Data Source=:memory:");
            await first.OpenAsync(cancellationToken);
            await second.OpenAsync(cancellationToken);
            var journey = new SharedInventoryJourney(first, second);
            await journey.Primary.Database.EnsureCreatedAsync(cancellationToken);
            await journey.Secondary.Database.EnsureCreatedAsync(cancellationToken);

            return journey;
        }

        internal Task<ScimResourceSnapshot> CreateOnSecondaryAsync(
            string source,
            CancellationToken cancellationToken
        ) => _lifetime
            .ServiceProvider
            .GetRequiredService<EfScimStore<SecondaryStore>>()
            .CreateAsync(
                new ScimProvisioningScope("tenant", source, "operator"),
                s_type,
                Body(Fdo, new { fdoVoucher = SecondVoucher }),
                cancellationToken);

        internal async Task RefuseUnroutedSourcesAsync(
            CancellationToken cancellationToken
        )
        {
            foreach (var source in new[] { "only-on-primary", "ambiguous" })
            {
                await ScimSqliteInventory.ArrangeRefusalAsync(() => CreateOnSecondaryAsync(source, cancellationToken));
            }
        }

        internal async Task<(string? One, string? Two)> CreateOnBothStoresAsync(
            CancellationToken cancellationToken
        )
        {
            var a = await _lifetime
                .ServiceProvider
                .GetRequiredService<EfScimStore<PrimaryStore>>()
                .CreateAsync(s_scope, s_type, Body(Fdo, new { fdoVoucher = FirstVoucher }), cancellationToken);

            var b = await CreateOnSecondaryAsync(s_scope.SourceId, cancellationToken);

            return (a
                .Resource
                .GetProperty("id")
                .GetString(), b
                .Resource
                .GetProperty("id")
                .GetString());
        }

        internal async Task DispatchAllAsync(
            CancellationToken cancellationToken
        )
        {
            foreach (var dispatcher in _lifetime
                .ServiceProvider
                .GetServices<IScimDeliveryRegistration>()
                .Select(registration => registration.Resolve(_lifetime.ServiceProvider)))
            {
                await dispatcher.DispatchAsync(cancellationToken);
            }
        }
    }
}
