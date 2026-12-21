using System.Collections.Immutable;
using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipPatchSpecification<TServer>
{
    private const string PriorProjection = "SCIM prior membership projection";

    private static EfScimStore<DbContext> CreateStore(
        DbContext context
    ) => new(context, new ScimUserNamePreparation(), TimeProvider.System, []);

    private static ImmutableArray<ScimPatchOperation> Patch(
        string operations
    ) => ScimPatchParser.Parse(
        Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":""" + operations + "}"),
        ScimMembershipPatchValues.Groups);

    private static async Task<string> CreateUserAsync(
        EfScimStore<DbContext> store,
        ScimProvisioningScope scope,
        string userName,
        CancellationToken cancellationToken
    ) => (await store.CreateUserAsync(scope, new ScimUserCreate(userName), cancellationToken)).Id;

    private static Task<string> GroupAsync(
        EfScimStore<DbContext> store,
        ScimProvisioningScope scope,
        string name,
        string[] children,
        CancellationToken cancellationToken
    ) => GroupAsync(store, scope, name, children, null, cancellationToken);

    private static async Task<string> GroupAsync(
        EfScimStore<DbContext> store,
        ScimProvisioningScope scope,
        string name,
        string[] children,
        string? externalId,
        CancellationToken cancellationToken
    )
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimMembershipPatchValues.Groups.BaseSchema.Id },
                externalId,
                displayName = name,
                members = children.Select(value => new { value }),
            });

        var result = await store.CreateAsync(
            scope,
            ScimMembershipPatchValues.Groups,
            ScimResourceInputValidator.Parse(body, ScimMembershipPatchValues.Groups),
            cancellationToken);

        return result
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The arranged group has no id.");
    }

    /// <summary>Reads the group affiliations of a user as group id and membership type.</summary>
    private static async Task<Dictionary<string, string?>> ReadAffiliationsAsync(
        EfScimStore<DbContext> store,
        ScimProvisioningScope scope,
        string user,
        CancellationToken cancellationToken
    )
    {
        var snapshot = await store.GetAsync(scope, ScimMembershipPatchValues.Users, user, cancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        return snapshot
            .Resource
            .GetProperty("groups")
            .EnumerateArray()
            .ToDictionary(
                item => item
                        .GetProperty("value")
                        .GetString()
                    ?? "",
                item => item
                    .GetProperty("type")
                    .GetString(),
                StringComparer.Ordinal);
    }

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

    private async Task<MembershipLab> CreateLabAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lab = new MembershipLab(database);
        try
        {
            await lab.StartAsync(cancellationToken);
            return lab;
        }
        catch
        {
            await lab.DisposeAsync();
            throw;
        }
    }

    /// <summary>A store on a created database whose contexts report the SQL they read.</summary>
    private sealed class MembershipLab : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private DbContext? _db;
        private DbContextOptions? _options;

        public MembershipLab(
            ScimTestDatabase database
        )
        {
            _database = database;
        }

        internal ScimQueryObserver Observer { get; } = new();

        internal DbContext Db => _db ?? throw new InvalidOperationException("The lab is not started.");

        internal EfScimStore<DbContext> Store => CreateStore(Db);

        public async ValueTask DisposeAsync()
        {
            if (_db is not null)
            {
                await _db.DisposeAsync();
            }

            await _database.DisposeAsync();
        }

        /// <summary>Creates another context on the database; the caller disposes it.</summary>
        internal DbContext NewContext()
            => new(_options ?? throw new InvalidOperationException("The lab is not started."));

        internal async Task StartAsync(
            CancellationToken cancellationToken
        )
        {
            _options = _database
                .UseScim(new DbContextOptionsBuilder())
                .AddInterceptors(Observer)
                .Options;

            _db = new DbContext(_options);
            await _db.Database.EnsureCreatedAsync(cancellationToken);
        }

        /// <summary>Counts the reads of the prior membership projection since the observer was cleared.</summary>
        internal int PriorProjectionReads() => Observer.Reads.Count(sql => sql.Contains(
            PriorProjection,
            StringComparison.Ordinal));
    }
}
