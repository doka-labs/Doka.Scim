using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Doka.AspNetCore.Scim;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The recorded elements in which a mirroring client sent its members: what a later agreement no longer names is
/// removed, and a lost fingerprint key is never replaced while records depend on it.
/// </summary>
public abstract class ScimMemberCarrierSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string External = "emails.ExternalMail";
    private const string Renamed = "emails.PartnerMail";

    protected ScimMemberCarrierSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_AgreementRenamedAMember_ReplacesItsRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        await rig.CreateAsync(Write([External], [External]));

        // Act
        await rig.ReplaceAsync("ada", Write([Renamed], [Renamed]));

        // Assert
        Assert.Equal([Renamed], await rig.RecordedAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_AgreementDroppedItsMember_RemovesTheRecordWithoutANewVersion(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        await rig.CreateAsync(Write([External], [External]));

        // Act
        var replaced = await rig.ReplaceAsync("ada", Write([], []));

        // Assert
        Assert.Empty(await rig.RecordedAsync());
        Assert.Equal(1, replaced.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_WriteWithoutAStillAgreedMember_KeepsItsRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        await rig.CreateAsync(Write([External], [External]));

        // Act
        await rig.ReplaceAsync("ada", Write([], [External, Renamed]));

        // Assert
        Assert.Equal([External], await rig.RecordedAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_AfterTheFingerprintKeyWasLost_Returns503AndKeepsTheRecord(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        await rig.CreateAsync(Write([External], [External]));
        await rig.LoseKeyAsync();

        // Act
        var error = await Record.ExceptionAsync(() => rig.ReplaceAsync("eve", Write([Renamed], [Renamed])));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal([External], await rig.RecordedAsync());
        Assert.False(await rig.HasKeyAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadCarriersAsync_AfterTheFingerprintKeyWasLost_Returns503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        await rig.CreateAsync(Write([External], [External]));
        await rig.LoseKeyAsync();

        // Act
        var error = await Record.ExceptionAsync(rig.RecordedAsync);
        var read = await Record.ExceptionAsync(rig.ReadAsync);

        // Assert
        Assert.Null(error);
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(read)
                .Status);
    }

    private static ScimMemberCarrierWrite Write(
        IEnumerable<string> located,
        IEnumerable<string> members
    ) => new(
        "client",
        located
            .Select(member => new ScimMemberCarrierLocator(
                member,
                null,
                "emails",
                null,
                ImmutableDictionary
                    .Create<string, string>(StringComparer.Ordinal)
                    .Add("type", "work")))
            .ToArray(),
        [],
        members,
        false);

    /// <summary>One stored User whose writes carry the carrier request of a mirroring client.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly DbContext _db;
        private readonly ServiceProvider _services;
        private readonly EfScimStore<DbContext> _store;
        private string _id = string.Empty;

        private Rig(
            ScimTestDatabase database,
            DbConnection connection
        )
        {
            _database = database;
            _connection = connection;
            _db = new DbContext(
                database
                    .UseHost(new DbContextOptionsBuilder(), connection)
                    .UseScimStore()
                    .Options);

            _services = new ServiceCollection()
                .AddScimTestBudget()
                .AddSingleton(_db)
                .AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>()
                .AddSingleton(TimeProvider.System)
                .AddSingleton<IDataProtectionProvider>(new ScimRetainedKeyRing())
                .AddScimProvider()
                .BuildServiceProvider();

            _store = EfScimStore<DbContext>.Create(_services);
        }

        private static ScimProvisioningScope Scope => new("tenant", "source", "actor");

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<Rig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var rig = new Rig(database, connection);
            await rig._db.Database.EnsureCreatedAsync(TestCancellationToken);

            return rig;
        }

        internal async Task CreateAsync(
            ScimMemberCarrierWrite write
        )
        {
            var created = await _store.CreateAsync(
                Scope.WithMemberCarriers(write),
                ScimIdentityResourceTypes.User,
                Body("ada"),
                TestCancellationToken);

            _id = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The user has no id.");
        }

        internal Task<ScimResourceSnapshot> ReplaceAsync(
            string userName,
            ScimMemberCarrierWrite write
        ) => _store.ReplaceAsync(
            Scope.WithMemberCarriers(write),
            ScimIdentityResourceTypes.User,
            _id,
            Body(userName),
            null,
            TestCancellationToken);

        internal Task<ScimMemberCarriers> ReadAsync() => _store.ReadCarriersAsync(
            Scope,
            ScimIdentityResourceTypes.User,
            "client",
            [_id],
            TestCancellationToken);

        internal async Task<string[]> RecordedAsync()
        {
            _db.ChangeTracker.Clear();
            var row = await _db
                .Set<ScimMemberCarrierRecord>()
                .AsNoTracking()
                .SingleAsync(TestCancellationToken);

            return (JsonNode
                        .Parse(row.Carriers)?["client"] as JsonObject
                    ?? [])
                .Select(member => member.Key)
                .ToArray();
        }

        internal Task<int> LoseKeyAsync()
        {
            _db.ChangeTracker.Clear();

            return _db
                .Set<ScimIndexKeyEnvelope>()
                .ExecuteDeleteAsync(TestCancellationToken);
        }

        internal Task<bool> HasKeyAsync() => _db
            .Set<ScimIndexKeyEnvelope>()
            .AnyAsync(TestCancellationToken);

        private static ScimResourceInput Body(
            string userName
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                    userName,
                    emails = new[]
                    {
                        new
                        {
                            type = "work",
                            value = "ada@work.example",
                        },
                    },
                }),
            ScimIdentityResourceTypes.User);
    }
}
