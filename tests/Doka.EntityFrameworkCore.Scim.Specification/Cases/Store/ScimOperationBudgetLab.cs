using System.Collections.Immutable;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>How a write of the budget lab reaches the host application.</summary>
public enum ScimBudgetIntegration
{
    /// <summary>A mapping stages a host row in the store context.</summary>
    Local,

    /// <summary>A mapping stages a host row in a second context of the store transaction.</summary>
    Shared,

    /// <summary>The write queues a delivery to a target.</summary>
    Durable,
}

/// <summary>
/// A store whose operations run under the default budget of 30 seconds on a clock that the test moves at a chosen
/// step of the database work.
/// </summary>
internal sealed class ScimOperationBudgetLab : IAsyncDisposable
{
    private static readonly ScimResourceTypeDefinition s_type = ScimIdentityResourceTypes.User;
    private static readonly ScimProvisioningScope s_scope = new("budget", "source", "client");

    private static readonly ImmutableArray<ScimPatchOperation> s_rename = ScimPatchParser.Parse(
        ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":"""u8
            + """[{"op":"replace","path":"displayName","value":"Renamed"}]}"""u8).ToArray(),
        s_type);

    private readonly ScimAdapterHost _host;
    private readonly ServiceProvider _services;

    private ScimOperationBudgetLab(
        ScimAdapterHost host,
        ScimBudgetIntegration integration
    )
    {
        _host = host;
        Step = new ScimBudgetStep(Clock);
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddDbContext<ScimAdapterContext>(options =>
        {
            host.ConfigureFixture(options);
            options.AddInterceptors(Step.Commands, Step.Transactions);
        });

        services.AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing());
        services.AddScimResourceStore<ScimAdapterContext>();
        Integrate(services, integration);
        _services = services.BuildServiceProvider();
    }

    internal ScimJumpClock Clock { get; } = new();

    internal ScimBudgetStep Step { get; }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _host.DisposeAsync();
    }

    internal static async Task<ScimOperationBudgetLab> StartAsync(
        ScimTestDatabase database,
        ScimBudgetIntegration integration,
        CancellationToken cancellationToken,
        bool retrying = false
    ) => new(
        await ScimAdapterHost.StartAsync(
            database,
            services =>
            {
                if (retrying)
                {
                    services.AddScoped<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>();
                }
            },
            _ => { },
            cancellationToken),
        integration);

    /// <summary>Opens a scope of the host without the interceptors of the lab.</summary>
    internal AsyncServiceScope CreateHostScope() => _host.CreateScope();

    internal async Task<string> CreateAsync(
        string userName,
        CancellationToken cancellationToken
    )
    {
        await using var request = _services.CreateAsyncScope();
        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { s_type.BaseSchema.Id },
                    userName,
                }),
            s_type);

        var created = await ScimOperationBudget.WriteAsync(
            request.ServiceProvider,
            token => request
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(s_scope, s_type, input, token),
            cancellationToken);

        return created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The created user has no id.");
    }

    internal async Task RenameAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var request = _services.CreateAsyncScope();
        await ScimOperationBudget.WriteAsync(
            request.ServiceProvider,
            token => request
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .PatchAsync(s_scope, s_type, id, s_rename, null, token),
            cancellationToken);
    }

    internal async Task<ScimResourceSnapshot?> GetAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var request = _services.CreateAsyncScope();

        return await ScimOperationBudget.ReadAsync(
            request.ServiceProvider,
            token => request
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .GetAsync(s_scope, s_type, id, token),
            cancellationToken);
    }

    internal async Task<ScimIdentityPage> SearchAsync(
        CancellationToken cancellationToken
    )
    {
        await using var request = _services.CreateAsyncScope();

        return await ScimOperationBudget.ReadAsync(
            request.ServiceProvider,
            token => request
                .ServiceProvider
                .GetRequiredService<IScimIdentitySearch>()
                .SearchAsync(
                    new ScimIdentitySearchRequest(
                        s_scope,
                        s_type,
                        null,
                        "userName",
                        false,
                        1,
                        10,
                        true,
                        null,
                        (_, _) => true,
                        null),
                    token),
            cancellationToken);
    }

    /// <summary>Counts the rows the inventory holds.</summary>
    internal async Task<(int Resources, int HostValues, int Journal, int Deliveries)> CountAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = CreateHostScope();
        var context = scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();

        return (await context
            .Set<ScimResourceRecord>()
            .CountAsync(cancellationToken), await context
            .Set<ScimHostValue>()
            .CountAsync(cancellationToken), await context
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken), await context
            .Set<ScimDeliveryMessage>()
            .CountAsync(cancellationToken));
    }

    private void Integrate(
        ServiceCollection services,
        ScimBudgetIntegration integration
    )
    {
        switch (integration)
        {
            case ScimBudgetIntegration.Local:
                services
                    .AddScoped<IScimResourceMapping<ScimAdapterContext>, ScimHostValueMapping<ScimAdapterContext>>();

                break;
            case ScimBudgetIntegration.Shared:
                services
                    .AddScimSharedTransactionMapping<ScimAdapterContext, Secondary, ScimHostValueMapping<Secondary>>((_,
                        connection,
                        options) =>
                    {
                        _host.ConfigureFixture(options);
                        var relational = RelationalOptionsExtension.Extract(options.Options);
                        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
                            relational.WithConnection(connection, false));
                    });

                break;
            case ScimBudgetIntegration.Durable:
                services
                    .AddSingleton<ScimIdReceiver>()
                    .AddScimTargetDelivery<ScimAdapterContext, ScimIdReceiver>(
                        new ScimDeliveryProfile(
                            s_scope.TenantId,
                            s_scope.SourceId,
                            "receiver",
                            "identity",
                            1,
                            s_type,
                            [
                                new ScimFilterPath(null, "userName", null),
                                new ScimFilterPath(null, "displayName", null),
                            ]));

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(integration));
        }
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
