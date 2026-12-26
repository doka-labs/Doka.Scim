using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCredentialSpecification<TServer>
{
    private enum CredentialStage
    {
        Started,
        Refused,
        Created,
        ReplacedWithoutPassword,
        OtherCreated,
    }

    /// <summary>
    /// A credential store on its own database and connection with a recording password derivation; the write grant
    /// for passwords can be revoked by the first derivation.
    /// </summary>
    private sealed class CredentialRig : IAsyncDisposable
    {
        private readonly ScimKdfCapacity _capacity = new();
        private readonly DbConnection _connection;
        private readonly ScimTestDatabase _database;
        private CredentialStage _stage = CredentialStage.Started;

        private CredentialRig(
            ScimTestDatabase database,
            DbConnection connection,
            bool revokeOnDerive,
            Action<DbContextOptionsBuilder>? configure
        )
        {
            _database = database;
            _connection = connection;
            var builder = database
                .UseHost(new DbContextOptionsBuilder(), connection)
                .UseScimStore();

            configure?.Invoke(builder);
            Options = builder.Options;
            Crypto = new RecordingAdapter(() =>
            {
                Permitted = !revokeOnDerive;
                Deriving?.Invoke();
            });

            Processor = new ScimCredentialProcessor(new ScimPasswordPreparation(), Policy, Crypto, _capacity);
            Db = new DbContext(Options);
            Service = new EfScimStore<DbContext>(
                Db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                credentials: Processor);
        }

        internal DbContextOptions Options { get; }

        internal RecordingAdapter Crypto { get; }

        internal HostPolicy Policy { get; } = new();

        /// <summary>Gets or sets what happens elsewhere while a password is derived.</summary>
        internal Action? Deriving { get; set; }

        internal ScimCredentialProcessor Processor { get; }

        internal DbContext Db { get; }

        internal EfScimStore<DbContext> Service { get; }

        internal bool Permitted { get; private set; } = true;

        internal string Id { get; private set; } = string.Empty;

        internal long Revision { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _connection.DisposeAsync();
            await _database.DisposeAsync();
            _capacity.Dispose();
        }

        internal static async Task<CredentialRig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool revokeOnDerive = false,
            Action<DbContextOptionsBuilder>? configure = null
        )
        {
            var database = await server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
            var connection = database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var rig = new CredentialRig(database, connection, revokeOnDerive, configure);
            await rig.Db.Database.EnsureCreatedAsync(TestCancellationToken);

            return rig;
        }

        /// <summary>Moves the store through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            CredentialStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        /// <summary>
        /// Assigns a new password through a patch or a replace, under a grant the derivation revokes.
        /// </summary>
        internal Task<ScimResourceSnapshot> UpdatePasswordAsync(
            string id,
            bool patch,
            ScimWriteGuard? guard = null
        )
        {
            var scope = ScimCredentialValues.OktaScope.WithWritePolicy((_, field) => field != "password" || Permitted);
            var operations = ScimPatchParser.Parse(
                """
                    {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                     "Operations":[{"op":"replace","path":"password","value":"synthetic example"}]}
                    """u8.ToArray(),
                UserType);

            return patch
                ? Service.PatchAsync(scope, UserType, id, operations, guard, TestCancellationToken)
                : Service.ReplaceAsync(scope, UserType, id, Body("synthetic example"), guard, TestCancellationToken);
        }

        /// <summary>Renames the user on a connection of its own, as a concurrent request does.</summary>
        internal async Task RenameElsewhereAsync(
            string id,
            string userName
        )
        {
            await using var connection = _database.CreateScimConnection();
            await connection.OpenAsync(TestCancellationToken);
            var options = _database
                .UseHost(new DbContextOptionsBuilder(), connection)
                .UseScimStore()
                .Options;

            await using var db = new DbContext(options);
            var store = new EfScimStore<DbContext>(db, new ScimUserNamePreparation(), TimeProvider.System, []);
            var patch = ScimPatchParser.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { ScimMessageUris.PatchOp },
                        Operations = new[]
                        {
                            new
                            {
                                op = "replace",
                                path = "userName",
                                value = userName,
                            },
                        },
                    }),
                UserType);

            await store.PatchAsync(ScimCredentialValues.OktaScope, UserType, id, patch, null, TestCancellationToken);
        }

        // WHY: The refused attempts must precede the first creation for the derivation count, and the second source
        // follows the replacement of the first user, as in a running directory.
        private async Task EnterAsync(
            CredentialStage stage
        )
        {
            switch (stage)
            {
                case CredentialStage.Refused:
                    _ = await Record.ExceptionAsync(() => Service.CreateAsync(
                        ScimCredentialValues.OktaScope.WithWritePolicy((_, field) => field != "password"),
                        UserType,
                        Body(Password),
                        TestCancellationToken));

                    _ = await Record.ExceptionAsync(() => Service.CreateAsync(
                        ScimCredentialValues.OktaScope,
                        UserType,
                        Body(""),
                        TestCancellationToken));

                    break;
                case CredentialStage.Created:
                    var saved = await Service.CreateAsync(
                        ScimCredentialValues.OktaScope,
                        UserType,
                        Body(Password),
                        TestCancellationToken);

                    (Id, Revision) = (IdOf(saved), saved.Revision);
                    break;
                case CredentialStage.ReplacedWithoutPassword:
                    await Service.ReplaceAsync(
                        ScimCredentialValues.OktaScope,
                        UserType,
                        Id,
                        Body(null),
                        null,
                        TestCancellationToken);

                    break;
                case CredentialStage.OtherCreated:
                    await Service.CreateAsync(
                        ScimCredentialValues.CredentialRig.Other,
                        UserType,
                        Body(Password),
                        TestCancellationToken);

                    break;
                case CredentialStage.Started:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }
}
