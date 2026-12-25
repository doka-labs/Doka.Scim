using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPasswordStoreSpecification<TServer>
{
    /// <summary>A store with the shipped Argon2id on its own database, for one User of one source.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        private readonly ScimKdfCapacity _capacity = new(queueLimit: 4, wait: TimeSpan.FromSeconds(30));
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private readonly DbContext _db;
        private readonly ScimCredentialProcessor _processor;
        private string _id = string.Empty;

        private Rig(
            ScimTestDatabase database,
            DbConnection connection,
            IScimPasswordAssignmentPolicy? policy,
            IScimPasswordPepper? pepper,
            IScimPasswordContextGrant? grant
        )
        {
            _database = database;
            _connection = connection;
            Options = OptionsOf(connection);
            _processor = new ScimCredentialProcessor(
                new ScimPasswordPreparation(),
                policy ?? new ScimOfflinePasswordPolicy(),
                new ScimArgon2id(),
                _capacity,
                pepper,
                contextGrant: grant ?? new Grant(_ => true));

            _db = new DbContext(Options);
        }

        internal DbContextOptions Options { get; }

        internal ScimProvisioningScope Scope { get; } = new("tenant", "source", "actor");

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
            _capacity.Dispose();
        }

        internal static async Task<Rig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            IScimPasswordAssignmentPolicy? policy = null,
            IScimPasswordPepper? pepper = null,
            IScimPasswordContextGrant? grant = null
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var rig = new Rig(database, connection, policy, pepper, grant);
            await rig._db.Database.EnsureCreatedAsync(TestCancellationToken);

            return rig;
        }

        internal async Task CreateAsync(
            string password
        )
        {
            var created = await Store(_db)
                .CreateAsync(Scope, UserType, Body(password), TestCancellationToken);

            _id = created
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The user has no id.");
        }

        internal Task<ScimResourceSnapshot> UpdateAsync(
            string password,
            bool patch
        ) => UpdateAsync(_db, password, patch);

        /// <summary>Replaces the password on a connection of its own, as a concurrent request does.</summary>
        internal async Task UpdateElsewhereAsync(
            string password
        )
        {
            await using var connection = _database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            await using var db = new DbContext(OptionsOf(connection));
            await UpdateAsync(db, password, false);
        }

        internal async Task<ScimPasswordVerifier> VerifierAsync()
        {
            await using var read = new DbContext(Options);

            return (await read
                    .Set<ScimUser>()
                    .AsNoTracking()
                    .SingleAsync(TestCancellationToken)).PasswordVerifier
                ?? throw new InvalidOperationException("The user has no verifier.");
        }

        internal async Task<bool> VerifiesAsync(
            string password
        ) => await _processor.VerifyAsync(Scope, await VerifierAsync(), password.AsMemory(), TestCancellationToken);

        /// <summary>Clears one column of the stored verifier, as a faulty data repair would.</summary>
        internal async Task ClearColumnAsync(
            string member
        )
        {
            var user = _db.Model.FindEntityType(typeof(ScimUser))
                ?? throw new InvalidOperationException("The model has no user.");

            var table = StoreObjectIdentifier.Create(user, StoreObjectType.Table)
                ?? throw new InvalidOperationException("The user has no table.");

            var column = user
                    .FindComplexProperty(nameof(ScimUser.PasswordVerifier))
                    ?.ComplexType
                    .FindProperty(member)
                    ?.GetColumnName(table)
                ?? throw new InvalidOperationException("The verifier has no such column.");

            var sql = _db.GetService<ISqlGenerationHelper>();
            await using var command = _connection.CreateCommand();
            command.CommandText =
                $"UPDATE {sql.DelimitIdentifier(table.Name, table.Schema)} SET {sql.DelimitIdentifier(column)} = NULL";

            await command.ExecuteNonQueryAsync(TestCancellationToken);
        }

        private Task<ScimResourceSnapshot> UpdateAsync(
            DbContext db,
            string password,
            bool patch
        )
        {
            if (!patch)
            {
                return Store(db)
                    .ReplaceAsync(Scope, UserType, _id, Body(password), null, TestCancellationToken);
            }

            var operations = ScimPatchParser.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { ScimMessageUris.PatchOp },
                        Operations = new[]
                        {
                            new
                            {
                                op = "replace",
                                path = "password",
                                value = password,
                            },
                        },
                    }),
                UserType);

            return Store(db)
                .PatchAsync(Scope, UserType, _id, operations, null, TestCancellationToken);
        }

        private DbContextOptions OptionsOf(
            DbConnection connection
        ) => _database
            .UseHost(new DbContextOptionsBuilder(), connection)
            .UseScimStore()
            .Options;

        private EfScimStore<DbContext> Store(
            DbContext db
        ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, [], credentials: _processor);

        private static ScimResourceInput Body(
            string password
        ) => ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { UserType.BaseSchema.Id },
                    userName = LoginName,
                    password,
                    emails = new[] { new { value = "harbor.office@anchor.example" } },
                }),
            UserType);
    }

    private sealed class Grant : IScimPasswordContextGrant
    {
        private readonly Func<string, bool> _allows;

        public Grant(
            Func<string, bool> allows
        )
        {
            _allows = allows;
        }

        public bool Allows(
            ScimProvisioningScope scope,
            string path,
            string value
        ) => _allows(value);

        public IReadOnlyList<string> GetServiceNames(
            ScimProvisioningScope scope
        ) => [];
    }

    private sealed class RefusingPolicy : IScimPasswordAssignmentPolicy
    {
        internal bool Refuses { get; set; }

        internal List<(string TenantId, string SourceId, string Password)> Decisions { get; } = [];

        public bool Allows(
            ScimProvisioningScope scope,
            ReadOnlySpan<byte> prepared,
            IReadOnlyList<string> context
        )
        {
            Decisions.Add((scope.TenantId, scope.SourceId, Encoding.UTF8.GetString(prepared)));

            return !Refuses;
        }
    }
}
