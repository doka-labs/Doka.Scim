using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimHostSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string WorkEmailPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
        "path":"emails[type eq \"work\"].value","value":"next@example.test"}]}
        """;

    private readonly ITestOutputHelper _output;

    protected ScimHostSpecification(
        TServer server,
        ITestOutputHelper output
    ) : base(server)
    {
        _output = output;
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_HostModel_StoresTheGroup(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var setup = host.Provider.CreateAsyncScope();
        var store = setup.ServiceProvider.GetRequiredService<IScimResourceStore>();

        // Act
        var group = await store.CreateGroupAsync(
            ScimHostValues.HostScope,
            new ScimGroupCreate("Admins"),
            cancellationToken);

        // Assert
        Assert.Equal(group, await store.GetGroupAsync(ScimHostValues.HostScope, group.Id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_SameSource_ReturnsTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var store = read.ServiceProvider.GetRequiredService<IScimResourceStore>();

        // Act
        var retrieved = await store.GetUserAsync(ScimHostValues.HostScope, host.UserId, cancellationToken);

        // Assert
        Assert.Equal("Alice", retrieved?.UserName);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_OtherSource_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var store = read.ServiceProvider.GetRequiredService<IScimResourceStore>();

        // Act
        var retrieved = await store.GetUserAsync(
            new ScimProvisioningScope("tenant", "other", "provisioner"),
            host.UserId,
            cancellationToken);

        // Assert
        Assert.Null(retrieved);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateUserAsync_NameDifferingOnlyInCase_Throws409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var store = read.ServiceProvider.GetRequiredService<IScimResourceStore>();

        // Act
        var failure = await Record.ExceptionAsync(() => store.CreateUserAsync(
            ScimHostValues.HostScope,
            new ScimUserCreate("ALICE"),
            cancellationToken));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(failure);
        Assert.NotNull(host.Probe.EntryTypes);
        _output.WriteLine(
            "EF entities attributed to the failed unique-name batch: " + string.Join(", ", host.Probe.EntryTypes));

        Assert.Equal(409, conflict.Status);
        Assert.Equal("uniqueness", conflict.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateGroupAsync_HostMappingFailsAfterStaging_ThrowsTheHostFailure(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var store = read.ServiceProvider.GetRequiredService<IScimResourceStore>();

        // Act
        var failure = await Record.ExceptionAsync(() => store.CreateGroupAsync(
            ScimHostValues.HostScope,
            new ScimGroupCreate("trigger failure"),
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_RejectedOrFailedWrites_LeaveOnlyTheCommittedReservationsJournalAndAccounts(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var store = read.ServiceProvider.GetRequiredService<IScimResourceStore>();
        _ = await Record.ExceptionAsync(() => store.CreateUserAsync(
            ScimHostValues.HostScope,
            new ScimUserCreate("ALICE"),
            cancellationToken));

        // Act
        _ = await Record.ExceptionAsync(() => store.CreateGroupAsync(
            ScimHostValues.HostScope,
            new ScimGroupCreate("trigger failure"),
            cancellationToken));

        // Assert
        var db = read.ServiceProvider.GetRequiredService<HostContext>();
        Assert.Equal(
            2,
            await db
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            2,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        Assert.Equal(2, await db.Accounts.CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_HostModelUser_StoresTheSecondRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var resources = read.ServiceProvider.GetRequiredService<IScimResourceService>();

        // Act
        var replacement = await resources.ReplaceAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            AliceWithEmail(),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(2, replacement.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FilterWithoutAMatch_ThrowsNoTarget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var resources = read.ServiceProvider.GetRequiredService<IScimResourceService>();
        await resources.ReplaceAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            AliceWithEmail(),
            null,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => resources.PatchAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            WorkEmailOperations(),
            null,
            cancellationToken));

        // Assert
        Assert.Equal(
            "noTarget",
            Assert.IsType<ScimProtocolException>(failure)
                .ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_FilterWithoutAMatch_KeepsTheRevisionAndTheEmail(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var resources = read.ServiceProvider.GetRequiredService<IScimResourceService>();
        await resources.ReplaceAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            AliceWithEmail(),
            null,
            cancellationToken);

        // Act
        _ = await Record.ExceptionAsync(() => resources.PatchAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            WorkEmailOperations(),
            null,
            cancellationToken));

        // Assert
        var actual = await resources.GetAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            cancellationToken);

        Assert.NotNull(actual);
        Assert.Equal(2, actual.Revision);
        Assert.Equal(
            "sample@example.test",
            actual
                .Resource
                .GetProperty("emails")[0]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task DeleteAsync_HostModelUser_RemovesItAndKeepsTheReservations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateHostModelAsync(databaseLevel, efLevel, cancellationToken);
        await using var read = host.Provider.CreateAsyncScope();
        var store = read.ServiceProvider.GetRequiredService<IScimResourceStore>();
        var resources = read.ServiceProvider.GetRequiredService<IScimResourceService>();
        _ = await Record.ExceptionAsync(() => store.CreateUserAsync(
            ScimHostValues.HostScope,
            new ScimUserCreate("ALICE"),
            cancellationToken));

        _ = await Record.ExceptionAsync(() => store.CreateGroupAsync(
            ScimHostValues.HostScope,
            new ScimGroupCreate("trigger failure"),
            cancellationToken));

        await resources.ReplaceAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            AliceWithEmail(),
            null,
            cancellationToken);

        _ = await Record.ExceptionAsync(() => resources.PatchAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            WorkEmailOperations(),
            null,
            cancellationToken));

        // Act
        await resources.DeleteAsync(
            ScimHostValues.HostScope,
            ScimIdentityResourceTypes.User,
            host.UserId,
            null,
            cancellationToken);

        // Assert
        Assert.Null(
            await resources.GetAsync(
                ScimHostValues.HostScope,
                ScimIdentityResourceTypes.User,
                host.UserId,
                cancellationToken));

        var db = read.ServiceProvider.GetRequiredService<HostContext>();
        Assert.Equal(
            2,
            await db
                .Set<ScimIdentityReservation>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            4,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    private static ScimResourceInput AliceWithEmail() => ScimResourceInputValidator.Parse(
        """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Alice",
            "emails":[{"value":"sample@example.test","primary":true}]}
            """u8.ToArray(),
        ScimIdentityResourceTypes.User);

    private static ImmutableArray<ScimPatchOperation> WorkEmailOperations() => ScimPatchParser.Parse(
        Encoding.UTF8.GetBytes(WorkEmailPatch),
        ScimIdentityResourceTypes.User);

    /// <summary>
    /// Creates the host database with its own account table and SCIM store, and creates the user "Alice" and the group
    /// "IT" through the store.
    /// </summary>
    private async Task<HostModel> CreateHostModelAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var services = new ServiceCollection();
        var probe = new AttributionProbe();
        services.AddDbContext<HostContext>(builder =>
        {
            // WHY: The options callback runs only while the provider built from these services is alive, and that
            // provider is disposed before database.
            // ReSharper disable once AccessToDisposedClosure
            database.UseHost(builder);
            builder.AddInterceptors(probe);
        });

        services.AddScimResourceStore<HostContext>("MyApp_");
        services.AddScoped<IScimCreateMapping<HostContext>, AccountMapping>();
        var host = new HostModel(database, services.BuildServiceProvider(), probe);
        await using var setup = host.Provider.CreateAsyncScope();
        var db = setup.ServiceProvider.GetRequiredService<HostContext>();
        var store = setup.ServiceProvider.GetRequiredService<IScimResourceStore>();
        await db
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        var user = await store.CreateUserAsync(
            ScimHostValues.HostScope,
            new ScimUserCreate("Alice", "ehr-7", "A", true),
            cancellationToken);

        var group = await store.CreateGroupAsync(
            ScimHostValues.HostScope,
            new ScimGroupCreate("IT"),
            cancellationToken);

        if (!Equals(group, await store.GetGroupAsync(ScimHostValues.HostScope, group.Id, cancellationToken)))
        {
            throw new InvalidOperationException("The created group cannot be read back unchanged.");
        }

        host.UserId = user.Id;

        return host;
    }

    /// <summary>
    /// Host database, its service provider and the save probe; disposes the provider before the database.
    /// </summary>
    private sealed class HostModel : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;

        internal HostModel(
            ScimTestDatabase database,
            ServiceProvider provider,
            AttributionProbe probe
        )
        {
            _database = database;
            Provider = provider;
            Probe = probe;
        }

        internal ServiceProvider Provider { get; }

        internal AttributionProbe Probe { get; }

        internal string UserId { get; set; } = string.Empty;

        public async ValueTask DisposeAsync()
        {
            await Provider.DisposeAsync();
            await _database.DisposeAsync();
        }
    }

    private sealed class AttributionProbe : SaveChangesInterceptor
    {
        internal string[]? EntryTypes { get; private set; }

        public override Task SaveChangesFailedAsync(
            DbContextErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.Exception is DbUpdateException error)
            {
                EntryTypes = error
                    .Entries
                    .Select(entry => entry.Metadata.ClrType.Name)

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();
            }

            return Task.CompletedTask;
        }
    }

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }

        public DbSet<LocalAccount> Accounts => Set<LocalAccount>();
    }

    private sealed class LocalAccount
    {
        public int Id { get; init; }
        public required string Label { get; init; }
    }

    private sealed class AccountMapping : IScimCreateMapping<HostContext>
    {
        public Task StageAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimStoredResource resource,
            CancellationToken cancellationToken
        )
        {
            context.Accounts.Add(new LocalAccount { Label = resource.DisplayName ?? resource.Id });
            if (resource.DisplayName == "trigger failure")
            {
                throw new InvalidOperationException("Observation of rollback after a staged host change.");
            }

            return Task.CompletedTask;
        }
    }
}
