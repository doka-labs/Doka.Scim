namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class EfScimSearchRateStorage<TContext> : IScimSearchRateStorage
    where TContext : DbContext
{
    private readonly IServiceScopeFactory _scopes;

    public EfScimSearchRateStorage(
        IServiceScopeFactory scopes
    )
    {
        _scopes = scopes;
    }

    public async Task<T> ExchangeAsync<T>(
        IReadOnlyList<string> partitions,
        Func<IDictionary<string, string?>, T> exchange,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(partitions);
        ArgumentNullException.ThrowIfNull(exchange);
        var keys = PartitionKeys(partitions);
        using var suppressed = new TransactionScope(
            TransactionScopeOption.Suppress,
            TransactionScopeAsyncFlowOption.Enabled);

        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TContext>();

            return await ScimStoreExecution
                .RunAsync(
                    db,
                    attemptCancellationToken => ExchangeOnceAsync(db, keys, exchange, attemptCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbException error) when (!error.IsTransient)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The search rate storage configuration could not be used.");
        }
        catch (Exception error) when (error is DbException or TimeoutException)
        {
            throw new ScimSearchRateUnavailableException(false, error);
        }
    }

    /// <summary>
    ///     Reads the partitions under the ledger fence, applies the exchange and stores the changed partitions in one
    ///     transaction; returns the result of the exchange.
    /// </summary>
    private static async Task<T> ExchangeOnceAsync<T>(
        TContext db,
        string[] keys,
        Func<IDictionary<string, string?>, T> exchange,
        CancellationToken cancellationToken
    )
    {
        db.ChangeTracker.Clear();
        var rows = db.Set<ScimSearchRateState>();
        await using var transaction = await db
            .Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        if (await rows
                .Where(row => row.StorageKey == ScimSearchRateState.Fence)
                .ExecuteUpdateAsync(
                    update => update.SetProperty(row => row.Revision, row => row.Revision + 1),
                    cancellationToken)
                .ConfigureAwait(false)
            != 1)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The installation budget ledger is unavailable.");
        }

        var existing = await rows
            .Where(row => keys.Contains(row.StorageKey))
            .AsNoTracking()
            .ToDictionaryAsync(row => row.StorageKey, row => row.Payload, cancellationToken)
            .ConfigureAwait(false);

        var active = keys.ToDictionary(key => key, existing.GetValueOrDefault, StringComparer.Ordinal);
        var result = exchange(active);
        RequireSamePartitions(active, keys);
        foreach (var key in keys)
        {
            var value = active[key];
            if (existing.GetValueOrDefault(key) == value)
            {
                continue;
            }

            var item = rows.Where(row => row.StorageKey == key);
            if (value is null)
            {
                await item
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (existing.ContainsKey(key))
            {
                await item
                    .ExecuteUpdateAsync(update => update.SetProperty(row => row.Payload, value), cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await InsertAsync(db, key, value, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        try
        {
            await transaction
                .CommitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is DbException or TimeoutException)
        {
            // WHY: The commit may have stored the exchange. Reporting the outcome as unknown, outside the transient
            // failures of the database, keeps a retrying strategy from applying the exchange a second time.
            throw new ScimSearchRateUnavailableException(true, error);
        }

        return result;
    }

    /// <summary>Returns the distinct partition keys and requires each to be an uppercase SHA-256 hex digest.</summary>
    private static string[] PartitionKeys(
        IReadOnlyList<string> partitions
    )
    {
        var keys = partitions
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (keys.Any(key
            => key == ScimSearchRateState.Fence || key.Length != 64 || key.Any(ch => !char.IsAsciiHexDigitUpper(ch))))
        {
            throw new ArgumentException("Expected SHA-256 partition keys.", nameof(partitions));
        }

        return keys;
    }

    private static void RequireSamePartitions(
        Dictionary<string, string?> active,
        string[] keys
    )
    {
        if (active.Count != keys.Length
            || keys.Any(key => !active.ContainsKey(key)))
        {
            throw new InvalidOperationException("The budget exchange changed its partition set.");
        }
    }

    private static async Task InsertAsync(
        TContext db,
        string key,
        string value,
        CancellationToken cancellationToken
    )
    {
        var entity = db.Model.RequiredEntityType(typeof(ScimSearchRateState));
        var table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
        var sql = db.GetService<ISqlGenerationHelper>();

        string Column(
            string property
        ) => sql.DelimitIdentifier(
            entity
                .GetProperty(property)
                .RequiredColumnName(table));

        var target = sql.DelimitIdentifier(table.Name, table.Schema);
        var command = $"INSERT INTO {target} ({Column(nameof(ScimSearchRateState.StorageKey))}, "
            + $"{Column(nameof(ScimSearchRateState.Revision))}, "
            + $"{Column(nameof(ScimSearchRateState.Payload))}) VALUES ({{0}}, 0, {{1}})";

        await db
            .Database
            .ExecuteSqlRawAsync(command, [key, value], cancellationToken)
            .ConfigureAwait(false);
    }
}
