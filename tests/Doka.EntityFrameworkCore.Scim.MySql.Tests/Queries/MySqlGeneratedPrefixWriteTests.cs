using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlGeneratedPrefixWriteTests
{
    private static readonly string[] s_patchSchemas = ["urn:ietf:params:scim:api:messages:2.0:PatchOp"];
    private readonly MySqlServer _server;

    public MySqlGeneratedPrefixWriteTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, "ScimResourceRecord.IdOrderPrefix")]
    [InlineData(true, "ScimResourceRecord.Revision")]
    public async Task PatchAsync_HostChangesAGeneratedPrefixOrTheApprovedRevision_ThrowsNamingTheProperty(
        bool originalRevision,
        string property
    )
    {
        // Arrange
        await using var batches = await SingleRowBatches.StartAsync(_server);
        var tampered =
            new DbContextOptionsBuilder(batches.Options).AddInterceptors(new ChangeApprovedValue(originalRevision));

        await using var rejected = new DbContext(tampered.Options);

        // Act
        var failure = await Record.ExceptionAsync(() => batches.PatchAsync(rejected));

        // Assert
        Assert.NotNull(failure);
        Assert.Contains(
            property,
            failure.GetBaseException()
                .Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PatchAsync_MemberAdditionAcrossSingleRowBatches_AddsTheGroupToTheUserAndRaisesItsRevision()
    {
        // Arrange
        await using var batches = await SingleRowBatches.StartAsync(_server);
        await using var writer = new DbContext(batches.Options);

        // Act
        await batches.PatchAsync(writer);

        // Assert
        await using var verify = new DbContext(batches.Options);
        var snapshot = await Store(verify)
            .GetAsync(batches.Scope, ScimIdentityResourceTypes.User, batches.UserId, TestCancellationToken);

        Assert.NotNull(snapshot);
        Assert.Equal(2, snapshot.Revision);
        Assert.Equal(
            batches.GroupId,
            snapshot
                .Resource
                .GetProperty("groups")[0]
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task PatchAsync_MemberAdditionAcrossSingleRowBatches_KeepsEveryGeneratedIdOrderPrefix()
    {
        // Arrange
        await using var batches = await SingleRowBatches.StartAsync(_server);
        await using var writer = new DbContext(batches.Options);

        // Act
        await batches.PatchAsync(writer);

        // Assert
        await using var verify = new DbContext(batches.Options);
        var prefixes = await verify
            .Set<ScimResourceRecord>()
            .Select(row => new
            {
                row.IdSort,
                Prefix = EF.Property<string>(row, "IdOrderPrefix"),
            })
            .ToListAsync(TestCancellationToken);

        Assert.Equal(2, prefixes.Count);
        Assert.All(prefixes, row => Assert.Equal(row.IdSort[..Math.Min(row.IdSort.Length, 256)], row.Prefix));
    }

    private static EfScimStore<DbContext> Store(
        DbContext db
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, []);

    /// <summary>
    /// A MySQL store that saves one row per batch, holding a group and a user, and the patch that adds the user to
    /// the group.
    /// </summary>
    private sealed class SingleRowBatches : IAsyncDisposable
    {
        private readonly MySqlDatabase _container;

        private SingleRowBatches(
            MySqlDatabase container,
            DbContextOptions options
        )
        {
            _container = container;
            Options = options;
        }

        internal DbContextOptions Options { get; }

        internal ScimProvisioningScope Scope { get; } = new("tenant", "source", "writer");

        internal string GroupId { get; private set; } = string.Empty;

        internal string UserId { get; private set; } = string.Empty;

        private ImmutableArray<ScimPatchOperation> Patch { get; set; }

        public ValueTask DisposeAsync() => _container.DisposeAsync();

        internal static async Task<SingleRowBatches> StartAsync(
            MySqlServer server
        )
        {
            var container = server.CreateDatabase("prefix_readback");
            await container.StartAsync(TestCancellationToken);
            var options = new DbContextOptionsBuilder()
                .UseMySql(
                    container.GetConnectionString(),
                    server.Version,
                    native => native
                        .UseScim()
                        .MaxBatchSize(1))
                .UseScimStore()
                .Options;

            var batches = new SingleRowBatches(container, options);
            await using var seed = new DbContext(options);
            await seed.Database.EnsureCreatedAsync(TestCancellationToken);
            batches.GroupId = (await Store(seed)
                .CreateGroupAsync(batches.Scope, new ScimGroupCreate("group"), TestCancellationToken)).Id;

            batches.UserId = (await Store(seed)
                .CreateUserAsync(batches.Scope, new ScimUserCreate("user"), TestCancellationToken)).Id;

            var packet = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = s_patchSchemas,
                    Operations = new[]
                    {
                        new
                        {
                            op = "add",
                            path = "members",
                            value = new[] { new { value = batches.UserId } },
                        },
                    },
                });

            batches.Patch = ScimPatchParser.Parse(packet, ScimIdentityResourceTypes.Group);

            return batches;
        }

        internal async Task PatchAsync(
            DbContext db
        )
        {
            await Store(db)
                .PatchAsync(Scope, ScimIdentityResourceTypes.Group, GroupId, Patch, null, TestCancellationToken);
        }
    }

    private sealed class ChangeApprovedValue : SaveChangesInterceptor
    {
        private readonly bool _originalRevision;

        public ChangeApprovedValue(
            bool originalRevision
        )
        {
            _originalRevision = originalRevision;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            var context = eventData.Context ?? throw new InvalidOperationException("The save has no context.");

            var row = context
                .ChangeTracker
                .Entries<ScimResourceRecord>()
                .First(entry => entry.State == EntityState.Modified);

            if (_originalRevision)
            {
                row.Property(resource => resource.Revision)
                    .OriginalValue += 10;
            }
            else
            {
                row.Property("IdOrderPrefix")
                    .CurrentValue = "00";
            }

            return ValueTask.FromResult(result);
        }
    }
}
