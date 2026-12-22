using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimAccountProjectionSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope Hr => new("tenant", "hr", "admin");
    private static ScimProvisioningScope Csv => new("partner", "csv", "admin");

    /// <summary>
    ///     Gets the HR source of the partner tenant, a separate inventory with the source name of the home.
    /// </summary>
    private static ScimProvisioningScope PartnerHr => new("partner", "hr", "admin");

    private static ScimAccountIdentity Account => new("local-account", "incarnation-1");
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                FormattableString.Invariant($"The arranged step returned {actual} instead of {expected}."));
        }
    }

    private static void RequireSequence<T>(
        T[] expected,
        IEnumerable<T> actual
    )
    {
        if (!expected.SequenceEqual(actual))
        {
            throw new InvalidOperationException("The arranged sequence differs from the expected one.");
        }
    }

    private static async Task SetStatus(
        EfScimStore<Db> store,
        ScimProvisioningScope scope,
        string id,
        bool? active
    )
    {
        var body = new JsonObject { ["userName"] = "one" };
        if (active.HasValue)
        {
            body["active"] = active.Value;
        }

        await Replace(store, scope, ScimIdentityResourceTypes.User, id, body);
    }

    private static Task<ScimResourceSnapshot> SetMembers(
        EfScimStore<Db> store,
        ScimProvisioningScope scope,
        string id,
        string name,
        string child
    ) => Replace(
        store,
        scope,
        ScimIdentityResourceTypes.Group,
        id,
        new JsonObject
        {
            ["displayName"] = name,
            ["members"] = new JsonArray(new JsonObject { ["value"] = child }),
        });

    private static Task<ScimResourceSnapshot> Replace(
        EfScimStore<Db> store,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        JsonObject document
    )
    {
        document["schemas"] = new JsonArray(type.BaseSchema.Id);

        return store.ReplaceAsync(
            scope,
            type,
            id,
            ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(document), type),
            null,
            TestCancellationToken);
    }

    private static async Task<string[]> ProviderRights(
        Db db
    ) => await db
        .Grants
        .OrderBy(row => row.Right)
        .Select(row => row.Right)
        .ToArrayAsync(TestCancellationToken);

    private static EfScimStore<Db> CreateStore(
        Db db,
        ScimAccountMapping<Db>? mapping = null
    ) => new(
        db,
        new ScimUserNamePreparation(),
        TimeProvider.System,
        [],
        mapping is null
            ? []
            : [mapping],
        mapping is null
            ? []
            : [mapping]);

    private static Db Create(
        ScimTestDatabase database,
        DbConnection connection,
        ScimQueryObserver? observer = null
    )
    {
        var builder = new DbContextOptionsBuilder<Db>();
        database
            .UseHost(builder, connection)
            .UseScimStore("Ac_");

        if (observer is not null)
        {
            builder.AddInterceptors(observer);
        }

        return new Db(builder.Options);
    }

    private static async Task<DbConnection> OpenAsync(
        ScimTestDatabase database
    )
    {
        var connection = database.CreateScimConnection();
        await connection.OpenAsync(TestCancellationToken);
        await using var db = Create(database, connection);
        await db.Database.EnsureCreatedAsync(TestCancellationToken);
        db.Accounts.Add(
            new LocalAccount
            {
                Administrative = true,
                Effective = true,
                LocalRight = true,
            });

        await db.SaveChangesAsync(TestCancellationToken);

        return connection;
    }

    private sealed class StepClock : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Utc;
    }

    private sealed class RejectWrite : IScimResourceMapping<Db>
    {
        public Task StageAsync(
            Db context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            ScimResourceSnapshot? before,
            ScimResourceSnapshot? after,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The next mapping rejected the change.");
    }

    private sealed class Receiver : IScimTargetReceiver, IScimAccountDeliveryProof
    {
        public Guid Evidence { get; } = Guid.NewGuid();
        public bool ProofAvailable { get; set; } = true;

        public bool Authorized { get; set; } = true;
        public List<ScimTargetOperation> Delivered { get; } = [];
        public JsonElement Payload { get; private set; }
        public ScimTargetOperation? LastAuthorization { get; private set; }

        public Task<long?> ObserveFenceAsync(
            string stream,
            ScimAccountIdentity identity,
            CancellationToken cancellationToken
        ) => Task.FromResult<long?>(
            identity == Account && Delivered.Count != 0
                ? Delivered[^1].Sequence
                : null);

        public Task<Guid?> ConfirmEffectAsync(
            ScimTargetOperation operation,
            string incarnation,
            CancellationToken cancellationToken
        ) => Task.FromResult<Guid?>(
            ProofAvailable && incarnation == Account.Incarnation && Delivered.LastOrDefault() == operation
                ? Evidence
                : null);

        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            IReadOnlyList<string> fields,
            CancellationToken cancellationToken
        )
        {
            LastAuthorization = operation;
            return Task.FromResult(Authorized);
        }

        public Task<ScimTargetResult> DeliverAsync(
            ScimTargetOperation operation,
            JsonElement values,
            CancellationToken cancellationToken
        )
        {
            Delivered.Add(operation);
            Payload = values.Clone();

            return Task.FromResult(new ScimTargetResult(ScimTargetOutcome.Confirmed));
        }
    }

    private sealed class Host : IScimAccountHost<Db>, IScimAccountOwnershipHost<Db>
    {
        public ScimAccountIdentity Identity { get; init; } = Account;
        public bool Automatic { get; set; }

        /// <summary>Gets whether every user resolves to an account of its own, keyed by the user id.</summary>
        public bool AccountPerUser { get; init; }

        public bool NewlyCreated { get; init; }
        public bool MutateOnAuthorize { get; set; }
        public bool DenyTargetBinding { get; set; }
        public ScimProfileProjection<LocalAccount>? Profile { get; set; }
        public int Resolutions { get; private set; }
        public ScimAccountProjection? Last { get; private set; }

        /// <summary>Gets every projection the host applied, in order.</summary>
        public List<ScimAccountProjection> Applied { get; } = [];

        /// <summary>Gets the tenant of the scope of the last applied projection.</summary>
        public string? LastTenant { get; private set; }

        public Task<ScimAccountIdentity?> ResolveAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            string userId,
            CancellationToken cancellationToken
        )
        {
            Resolutions++;

            return Task.FromResult(
                Automatic
                    ? AccountPerUser
                        ? Identity with { Key = userId }
                        : Identity
                    : null);
        }

        public async Task<ScimLocalAccount> ReadAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            ScimAccountIdentity account,
            CancellationToken cancellationToken
        )
        {
            if (account != Identity
                && !(AccountPerUser && account.Incarnation == Identity.Incarnation))
            {
                throw new InvalidOperationException("The store read an account the host did not resolve.");
            }

            var local = await db.Accounts.SingleAsync(cancellationToken);

            return new ScimLocalAccount(local.Administrative, local.SecurityLocked, NewlyCreated);
        }

        public Task AuthorizeAsync(
            Db db,
            ScimProvisioningScope scope,
            string target,
            string operation,
            string? userId,
            ScimAccountIdentity? account,
            CancellationToken cancellationToken
        )
        {
            if (scope.ActorId != "admin"
                || (DenyTargetBinding && operation == "link"))
            {
                throw new UnauthorizedAccessException();
            }

            return MutateOnAuthorize
                ? db.Accounts.ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.LocalRight, false),
                    cancellationToken)
                : Task.CompletedTask;
        }

        public async Task ApplyAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            var account = await db
                .Accounts
                .AsTracking()
                .SingleAsync(cancellationToken);

            Last = projection;
            Applied.Add(projection);
            LastTenant = scope.TenantId;
            foreach (var field in projection.ProfileFields)
            {
                var profile =
                    Profile ?? throw new InvalidOperationException("A profile effect needs the host profile.");

                profile.ApplyEffect(account, field, (row, _) => row.ProfileName = row.LocalName);
            }

            if (projection.HandoverStatus is { } handover)
            {
                account.Administrative = handover;
            }

            if (projection.EffectiveActive.HasValue)
            {
                account.Effective = projection.EffectiveActive.Value;
            }

            if (projection.SignalDeletionMarker)
            {
                account.Marker = true;
            }

            foreach (var right in projection.RemoveProviderRights)
            {
                db.Remove(
                    await db
                        .Grants
                        .AsTracking()
                        .SingleAsync(row => row.Right == right, cancellationToken));
            }

            foreach (var right in projection.AddProviderRights)
            {
                db.Add(new Grant { Right = right });
            }
        }

        public async Task<bool> TryStageOwnedDeletionAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        )
        {
            var local = await db.Accounts.SingleAsync(cancellationToken);
            if (local.LocalRight
                || projection.RemainingLinks != 0
                || projection.Account != Account)
            {
                return false;
            }

            db.Remove(local);

            return true;
        }

        public Task TransferRightsOnDetachAsync(
            Db db,
            ScimProvisioningScope scope,
            ScimAccountProjection projection,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The selected host has no authorized transfer.");
    }

    private sealed class LocalAccount
    {
        public int Id { get; init; }
        public bool Administrative { get; set; }
        public bool Effective { get; set; }
        public bool SecurityLocked { get; set; }
        public bool LocalRight { get; set; }
        public string? ProfileName { get; set; }
        public string? LocalName { get; init; } = "local-baseline";
        public bool Marker { get; set; }
    }

    private sealed class Grant
    {
        public int Id { get; init; }
        public string Right { get; init; } = "";
    }

    private sealed class Db : DbContext
    {
        public Db(
            DbContextOptions<Db> options
        ) : base(options) { }

        public DbSet<LocalAccount> Accounts => Set<LocalAccount>();
        public DbSet<Grant> Grants => Set<Grant>();
    }
}
