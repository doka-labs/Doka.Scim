using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Host-allocated endpoint application ids through a local mapping, a shared-transaction mapping and durable
/// target delivery.
/// </summary>
public abstract class ScimAllocatedIdIntegrationSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Local = "local";
    private const string Shared = "shared";
    private const string Durable = "durable";

    protected ScimAllocatedIdIntegrationSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(Local, true)]
    [DatabaseLines(Local, false)]
    [DatabaseLines(Shared, true)]
    [DatabaseLines(Shared, false)]
    [DatabaseLines(Durable, true)]
    [DatabaseLines(Durable, false)]
    public async Task CreateAsync_IdAllocatedForAnIntegration_UsesTheAllocatedId(
        int databaseLevel,
        int efLevel,
        string mode,
        bool opaque
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IntegrationLab.StartAsync(database, mode, opaque, cancellationToken);
        await using var request = lab.CreateScope();
        var store = request.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var created = await store.CreateAsync(
            lab.Scope,
            ScimAllocatedIdIntegrationValues.IntegrationLab.Type,
            ScimAllocatedIdIntegrationValues.IntegrationLab.Input,
            cancellationToken);

        // Assert
        Assert.Equal(
            lab.Id,
            created
                .Resource
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [DatabaseLines(Local, true)]
    [DatabaseLines(Local, false)]
    [DatabaseLines(Shared, true)]
    [DatabaseLines(Shared, false)]
    [DatabaseLines(Durable, true)]
    [DatabaseLines(Durable, false)]
    public async Task CreateAsync_AllocatedIdThatExists_Returns409(
        int databaseLevel,
        int efLevel,
        string mode,
        bool opaque
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IntegrationLab.StartAsync(database, mode, opaque, cancellationToken);
        await using var request = lab.CreateScope();
        var store = request.ServiceProvider.GetRequiredService<IScimResourceService>();
        await store.CreateAsync(
            lab.Scope,
            ScimAllocatedIdIntegrationValues.IntegrationLab.Type,
            ScimAllocatedIdIntegrationValues.IntegrationLab.Input,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateAsync(
            lab.Scope,
            ScimAllocatedIdIntegrationValues.IntegrationLab.Type,
            ScimAllocatedIdIntegrationValues.IntegrationLab.Input,
            cancellationToken));

        // Assert
        var collision = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, collision.Status);
    }

    [Theory]
    [DatabaseLines(Local, true)]
    [DatabaseLines(Local, false)]
    [DatabaseLines(Shared, true)]
    [DatabaseLines(Shared, false)]
    public async Task CreateAsync_IdAllocatedForAMapping_StagesOneHostValueWithTheId(
        int databaseLevel,
        int efLevel,
        string mode,
        bool opaque
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IntegrationLab.StartAsync(database, mode, opaque, cancellationToken);
        await using var request = lab.CreateScope();
        var store = request.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        await store.CreateAsync(
            lab.Scope,
            ScimAllocatedIdIntegrationValues.IntegrationLab.Type,
            ScimAllocatedIdIntegrationValues.IntegrationLab.Input,
            cancellationToken);

        // Assert
        await using var observe = lab.CreateScope();
        Assert.Equal(
            1,
            await observe
                .ServiceProvider
                .GetRequiredService<ScimAdapterContext>()
                .Set<ScimHostValue>()
                .CountAsync(row => row.ResourceId == lab.Id, cancellationToken));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task DispatchAsync_IdAllocatedForDurableDelivery_DeliversTheAllocatedId(
        int databaseLevel,
        int efLevel,
        bool opaque
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IntegrationLab.StartAsync(database, Durable, opaque, cancellationToken);
        await lab.CreateAsync(cancellationToken);
        await using var observe = lab.CreateScope();
        var dispatch = IntegrationLab.Dispatch(observe);

        // Act
        var progress = await dispatch.DispatchAsync(cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(lab.Id, Assert.Single(lab.Receiver.Ids));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task DispatchAsync_AfterTheDeliveryOfTheAllocatedId_IsIdle(
        int databaseLevel,
        int efLevel,
        bool opaque
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await IntegrationLab.StartAsync(database, Durable, opaque, cancellationToken);
        await lab.CreateAsync(cancellationToken);
        await using var observe = lab.CreateScope();
        var dispatch = IntegrationLab.Dispatch(observe);
        await dispatch.DispatchAsync(cancellationToken);

        // Act
        var progress = await dispatch.DispatchAsync(cancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Idle, progress);
    }

    /// <summary>
    /// A host whose allocator returns one fixed id, opaque or a version 7 UUID, and whose writes reach the host
    /// through the integration of the mode.
    /// </summary>
    private sealed class IntegrationLab : IAsyncDisposable
    {
        private static readonly Dictionary<string, Action<IntegrationLab, ServiceCollection>> s_integrations =
            new(StringComparer.Ordinal)
            {
                [Local] = (_, services) => services
                    .AddScoped<IScimResourceMapping<ScimAdapterContext>, ScimHostValueMapping<ScimAdapterContext>>(),
                [Shared] = (lab, services) => services
                    .AddScimSharedTransactionMapping<ScimAdapterContext, Secondary, ScimHostValueMapping<Secondary>>((_,
                        connection,
                        options) =>
                    {
                        lab._host.ConfigureFixture(options);
                        var relational = RelationalOptionsExtension.Extract(options.Options);
                        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                            relational.WithConnection(connection, false));
                    }),
                [Durable] = (lab, services) => services
                    .AddSingleton(lab.Receiver)
                    .AddScimTargetDelivery<ScimAdapterContext, ScimIdReceiver>(
                        new ScimDeliveryProfile(
                            lab.Scope.TenantId,
                            lab.Scope.SourceId,
                            "receiver",
                            "identity",
                            1,
                            ScimAllocatedIdIntegrationValues.IntegrationLab.Type,
                            [
                                new ScimFilterPath(
                                    ScimAllocatedIdIntegrationValues.IntegrationLab.Type.BaseSchema.Id,
                                    "applicationName",
                                    null),
                            ])),
            };

        private readonly ScimAdapterHost _host;
        private readonly ServiceProvider _services;

        private IntegrationLab(
            ScimAdapterHost host,
            string mode,
            bool opaque
        )
        {
            _host = host;
            Scope = new ScimProvisioningScope(
                "id-integration",
                mode + ScimAllocatedIdIntegrationValues.IntegrationLab.Suffixes[opaque],
                "host");

            Id = new Dictionary<bool, string>
            {
                [true] = "host % " + Scope.SourceId,
                [false] = "0190a6e5-0f5e-7c3a-8d2e-1b2c3d4e5f60",
            }[opaque];

            var services = new ServiceCollection();
            services.AddDbContext<ScimAdapterContext>(host.ConfigureFixture);
            services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
            services.AddScimResourceStore<ScimAdapterContext>();
            services.AddSingleton<IScimEndpointAuthenticationPolicy, ScimHostAllocation>();
            services.AddScoped(_ => new ScimResourceIdAllocator((_, _, _) => Id, (_, _) => opaque));
            s_integrations[mode](this, services);
            _services = services.BuildServiceProvider();
        }

        internal ScimProvisioningScope Scope { get; }

        internal string Id { get; }

        internal ScimIdReceiver Receiver { get; } = new();

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<IntegrationLab> StartAsync(
            ScimTestDatabase database,
            string mode,
            bool opaque,
            CancellationToken cancellationToken
        ) => new(await ScimAdapterHost.StartAsync(database, cancellationToken), mode, opaque);

        internal AsyncServiceScope CreateScope() => _services.CreateAsyncScope();

        internal async Task CreateAsync(
            CancellationToken cancellationToken
        )
        {
            await using var request = CreateScope();
            await request
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(
                    Scope,
                    ScimAllocatedIdIntegrationValues.IntegrationLab.Type,
                    ScimAllocatedIdIntegrationValues.IntegrationLab.Input,
                    cancellationToken);
        }

        internal static IScimDeliveryDispatcher Dispatch(
            AsyncServiceScope observe
        ) => observe
            .ServiceProvider
            .GetRequiredService<IScimDeliveryRegistration>()
            .Resolve(observe.ServiceProvider);
    }

    private sealed class Secondary : DbContext
    {
        public Secondary(
            DbContextOptions<Secondary> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder builder
        ) => ScimHostValue.ConfigureModel(builder);
    }
}
