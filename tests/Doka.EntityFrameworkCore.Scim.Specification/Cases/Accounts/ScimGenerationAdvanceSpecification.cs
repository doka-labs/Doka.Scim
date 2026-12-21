using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Activation and unbound reconciliation when an account mapping advances its generation.</summary>
public abstract class ScimGenerationAdvanceSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Target = "target";

    protected ScimGenerationAdvanceSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task PendingActivationAsync_UserCreatedWithoutAMapping_ListsOnlyThatUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await UnboundLab.StartAsync(database, cancellationToken);
        await lab.CreateUsersAsync(cancellationToken);

        // Act
        var pending = await lab.Admin.PendingActivationAsync(
            ScimGenerationAdvanceValues.Scope,
            Target,
            10,
            cancellationToken);

        // Assert
        Assert.Equal(
            lab.ExistingId,
            Assert.Single(pending)
                .UserId);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingActivationAsync_AfterTheActivation_ListsNoUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await UnboundLab.StartAsync(database, cancellationToken);
        await lab.ArrangeActivatedAsync(cancellationToken);

        // Act
        var pending = await lab.Admin.PendingActivationAsync(
            ScimGenerationAdvanceValues.Scope,
            Target,
            10,
            cancellationToken);

        // Assert
        Assert.Empty(pending);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingUnboundGenerationAsync_UserOfThePreviousGeneration_ListsThatUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await UnboundLab.StartAsync(database, cancellationToken);
        await lab.ArrangeActivatedAsync(cancellationToken);

        // Act
        var candidates = await lab.Admin.PendingUnboundGenerationAsync(
            ScimGenerationAdvanceValues.Scope,
            Target,
            10,
            cancellationToken);

        // Assert
        Assert.Equal(
            lab.UserId,
            Assert.Single(candidates)
                .UserId);
    }

    [Theory]
    [DatabaseLines]
    public async Task PendingUnboundGenerationAsync_AfterTheReconciliation_ListsNoUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await UnboundLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReconciledAsync(cancellationToken);

        // Act
        var candidates = await lab.Admin.PendingUnboundGenerationAsync(
            ScimGenerationAdvanceValues.Scope,
            Target,
            10,
            cancellationToken);

        // Assert
        Assert.Empty(candidates);
    }

    [Theory]
    [DatabaseLines]
    public async Task InspectAsync_AfterTheReconciliation_ReportsTheNextGeneration(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await UnboundLab.StartAsync(database, cancellationToken);
        await lab.ArrangeReconciledAsync(cancellationToken);

        // Act
        var account = await lab.Admin.InspectAsync(
            ScimGenerationAdvanceValues.Scope,
            Target,
            lab.UserId,
            cancellationToken);

        // Assert
        Assert.Equal(2, account?.Generation);
    }

    /// <summary>
    /// A user created under generation 1 of a mapping and a user created before any mapping, administered under
    /// generation 2; each stage adds one administrative step.
    /// </summary>
    private sealed class UnboundLab : IAsyncDisposable
    {
        private readonly ScimAdapterContext _db;
        private readonly ScimAdapterHost _host;
        private readonly AsyncServiceScope _scope;

        private UnboundLab(
            ScimAdapterHost host
        )
        {
            _host = host;
            _scope = host.CreateScope();
            _db = _scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
            var next = Mapping(2);
            Admin = new ScimAccountAdministration<ScimAdapterContext>(Store(next), [next]);
        }

        internal ScimAccountAdministration<ScimAdapterContext> Admin { get; }

        internal string UserId { get; private set; } = string.Empty;

        internal string ExistingId { get; private set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<UnboundLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        ) => new(await ScimAdapterHost.StartAsync(database, cancellationToken));

        internal async Task CreateUsersAsync(
            CancellationToken cancellationToken
        )
        {
            var user = await Store(Mapping(1))
                .CreateUserAsync(ScimGenerationAdvanceValues.Scope, new ScimUserCreate("unbound"), cancellationToken);

            UserId = user.Id;

            var withoutMapping = new EfScimStore<ScimAdapterContext>(
                _db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                []);

            ExistingId = (await withoutMapping.CreateUserAsync(
                ScimGenerationAdvanceValues.Scope,
                new ScimUserCreate("predates-mapping"),
                cancellationToken)).Id;
        }

        internal async Task ArrangeActivatedAsync(
            CancellationToken cancellationToken
        )
        {
            await CreateUsersAsync(cancellationToken);
            var activation = (await Admin.PendingActivationAsync(
                ScimGenerationAdvanceValues.Scope,
                Target,
                10,
                cancellationToken)).Single();

            await Admin.ActivateAsync(ScimGenerationAdvanceValues.Scope, activation, cancellationToken);
        }

        internal async Task ArrangeReconciledAsync(
            CancellationToken cancellationToken
        )
        {
            await ArrangeActivatedAsync(cancellationToken);
            var candidate = (await Admin.PendingUnboundGenerationAsync(
                ScimGenerationAdvanceValues.Scope,
                Target,
                10,
                cancellationToken)).Single();

            await Admin.ReconcileUnboundAsync(ScimGenerationAdvanceValues.Scope, candidate, cancellationToken);
        }

        private static ScimAccountMapping<ScimAdapterContext> Mapping(
            int generation
        ) => new(
            new ScimAccountPolicy(ScimGenerationAdvanceValues.Scope.TenantId, Target, generation, null, [])
            {
                LinkedTenants = ["partner"],
            },
            new Unmatched(),
            TimeProvider.System);

        private EfScimStore<ScimAdapterContext> Store(
            ScimAccountMapping<ScimAdapterContext> mapping
        ) => new(_db, new ScimUserNamePreparation(), TimeProvider.System, [], [mapping], [mapping]);
    }

    /// <summary>An account host that matches no local account; projections must not reach it.</summary>
    private sealed class Unmatched : IScimAccountHost<ScimAdapterContext>
    {
        public Task<ScimAccountIdentity?> ResolveAsync(
            ScimAdapterContext db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimAccountIdentity?>(null);

        public Task<ScimLocalAccount> ReadAsync(
            ScimAdapterContext db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The unmatched host has no account to read.");

        public Task AuthorizeAsync(
            ScimAdapterContext db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task ApplyAsync(
            ScimAdapterContext db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The unmatched host receives no projection.");
    }
}
