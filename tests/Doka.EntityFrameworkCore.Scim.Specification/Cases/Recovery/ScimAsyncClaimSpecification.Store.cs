using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncClaimSpecification<TServer>
{
    private static async Task<ScimAsyncRecord> FindAsync(
        IScimAsyncStore store,
        ScimAsyncIntent intent,
        CancellationToken cancellationToken
    ) => await store.FindAsync(intent.TransactionId, ClaimScope, cancellationToken)
        ?? throw new InvalidOperationException("The accepted operation is gone.");

    /// <summary>Claims the operation and returns its new state.</summary>
    private static async Task<ScimAsyncAttempt> ClaimAsync(
        ClaimStore claims,
        ScimAsyncAttempt read,
        CancellationToken cancellationToken
    )
    {
        var provisional = claims.Clock.Now + AttemptWindow;

        return await claims.Store.ClaimAsync([read], provisional, cancellationToken)
            ? new ScimAsyncAttempt(read.Intent, read.Number + 1, provisional)
            : throw new InvalidOperationException("The operation could not be claimed.");
    }

    /// <summary>Postpones the operation and returns its new state.</summary>
    private static async Task<ScimAsyncAttempt> PostponeAsync(
        ClaimStore claims,
        ScimAsyncAttempt read,
        CancellationToken cancellationToken
    )
    {
        var due = claims.Clock.Now + TimeSpan.FromSeconds(5);
        await claims.Store.PostponeAsync(read, due, cancellationToken);

        return new ScimAsyncAttempt(read.Intent, read.Number + 1, due);
    }

    private static Task<bool> FailAsync(
        ClaimStore claims,
        ScimAsyncAttempt attempt,
        CancellationToken cancellationToken
    ) => claims.Store.FailAsync(
        attempt,
        new ScimAsyncTerminal([1], ScimHttpStatusCodes.BadRequest, null, null)
        {
            CollectionKey = attempt.Intent.CollectionKey,
        },
        [],
        cancellationToken);

    private static ScimAsyncDueFilter DueNow(
        ClaimStore claims
    ) => new(claims.Clock.Now, DateTimeOffset.MinValue);

    private static async Task<string[]> DueAsync(
        ClaimStore claims,
        CancellationToken cancellationToken
    )
    {
        var pending = await claims.Store.ReadPendingWindowAsync(8, DueNow(claims), null, null, cancellationToken);

        return pending
            .Select(record => record.Intent.TransactionId)
            .ToArray();
    }

    private static async Task<ScimAsyncIntent[]> AcceptBatchAsync(
        IScimAsyncStore store,
        int count,
        CancellationToken cancellationToken
    )
    {
        var directory = Guid
            .NewGuid()
            .ToString("N");

        var parts = Enumerable
            .Range(0, count)
            .Select(index => Intent(ScimSecurityEvents.BulkTransaction(directory, index)) with
            {
                BatchSlot = new ScimAsyncBatchSlot(
                    directory,
                    index,
                    index,
                    "https://scim.example/AsyncResults/" + directory),
            })
            .ToArray();

        await store.AcceptBatchAsync(parts, cancellationToken);

        return parts;
    }

    private async Task<ClaimStore> OpenClaimStoreAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        var clock = new ScimAsyncRetryLab.RetryClock();

        return new ClaimStore(database, await BuildAsync(database, clock, cancellationToken), clock);
    }

    private static async Task<ScimAsyncIntent> AcceptAsync(
        IScimAsyncStore store,
        CancellationToken cancellationToken
    )
    {
        var intent = Intent(
            Guid
                .NewGuid()
                .ToString("N"));

        await store.AcceptAsync(intent, cancellationToken);

        return intent;
    }

    private static ScimAsyncIntent Intent(
        string transaction
    ) => new(transaction, ClaimScope, "User", "PATCH", "subject", RandomNumberGenerator.GetBytes(64))
    {
        CollectionKey = ScimAsyncIntent.CollectionKeyFor(ScimIdentityResourceTypes.User),
    };

    private static async Task<ServiceProvider> BuildAsync(
        ScimTestDatabase database,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddDbContext<Host>(options => database.UseHost(options));
        services.AddScimResourceStore<Host>("Claim_");
        var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync(cancellationToken);

        return provider;
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    /// <summary>Database, provider and scope of one claim case, disposed in reverse order.</summary>
    private sealed class ClaimStore : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;

        internal ClaimStore(
            ScimTestDatabase database,
            ServiceProvider provider,
            ScimAsyncRetryLab.RetryClock clock
        )
        {
            Clock = clock;
            _database = database;
            _provider = provider;
            _scope = provider.CreateAsyncScope();
        }

        internal ScimAsyncRetryLab.RetryClock Clock { get; }

        internal IScimAsyncStore Store => _scope.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
            await _database.DisposeAsync();
        }
    }
}
