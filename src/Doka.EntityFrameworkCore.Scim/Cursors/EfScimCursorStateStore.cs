namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class EfScimCursorStateStore<TContext> : IScimCursorStateStore, IScimCursorMaintenance,
    IScimCursorAuthorization
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly TContext _context;

    public EfScimCursorStateStore(
        TContext context,
        TimeProvider clock
    )
    {
        _context = context;
        _clock = clock;
    }

    public async Task<int> PurgeExpiredAsync(
        CancellationToken cancellationToken
    )
    {
        EnsureIndependentCommit();
        var deadline = _clock.GetUtcNow()
            .UtcTicks;

        return await _context
            .Set<ScimCursorReference>()
            .Where(row => row.ExpiresUtcTicks <= deadline)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task SaveAsync(
        ScimProvisioningScope scope,
        string key,
        byte[] protectedState,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    )
    {
        EnsureIndependentCommit();
        var entity = _context.Model.RequiredEntityType(typeof(ScimCursorReference));
        var table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
        var sql = _context.GetService<ISqlGenerationHelper>();
        var target = sql.DelimitIdentifier(table.Name, table.Schema);

        string Column(
            string property
        ) => sql.DelimitIdentifier(
            entity
                .GetProperty(property)
                .RequiredColumnName(table));

        try
        {
            await PurgeExpiredAsync(cancellationToken)
                .ConfigureAwait(false);

            // WHY: A continuation must commit independently of unrelated pending entries in the host change tracker.
            await _context
                .Database
                .OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await using var command = _context
                    .Database
                    .GetDbConnection()
                    .CreateCommand();

                string Bind(
                    string name,
                    object value
                )
                {
                    var parameter = command.CreateParameter();
                    parameter.ParameterName = sql.GenerateParameterName(name);
                    parameter.Value = value;
                    command.Parameters.Add(parameter);

                    return sql.GenerateParameterNamePlaceholder(name);
                }

                var storage = Bind("key", StorageKey(scope, key));
                var expires = Bind("expires", expiresAt.UtcTicks);
                var state = Bind("state", protectedState);
                command.CommandText = $"INSERT INTO {target} ({Column(nameof(ScimCursorReference.StorageKey))}, "
                    + $"{Column(nameof(ScimCursorReference.ExpiresUtcTicks))}, "
                    + $"{Column(nameof(ScimCursorReference.ProtectedState))}) VALUES ({storage}, {expires}, {state})";

                await command
                    .ExecuteNonQueryAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                await _context
                    .Database
                    .CloseConnectionAsync()
                    .ConfigureAwait(false);
            }
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    public async Task RetainIssuerProofAsync(
        ScimProvisioningScope scope,
        string key,
        byte[] proof,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    )
    {
        EnsureIndependentCommit();
        var storage = StorageKey(scope, key);
        var expires = expiresAt.UtcTicks;
        var rows = _context
            .Set<ScimCursorReference>()
            .Where(row => row.StorageKey == storage);

        try
        {
            if (await rows
                .AnyAsync(row => row.ExpiresUtcTicks >= expires, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }

            var extend = rows.Where(row => row.ExpiresUtcTicks < expires);
            if (await extend
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(row => row.ExpiresUtcTicks, expires),
                        cancellationToken)
                    .ConfigureAwait(false)
                == 1)
            {
                return;
            }

            try
            {
                await SaveAsync(scope, key, proof, expiresAt, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.ServiceUnavailable)
            {
                // WHY: Concurrent issuers may have claimed this key between the read and insert.
                if (await extend
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(row => row.ExpiresUtcTicks, expires),
                            cancellationToken)
                        .ConfigureAwait(false)
                    == 0
                    && !await rows
                        .AnyAsync(row => row.ExpiresUtcTicks >= expires, cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw;
                }
            }
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    public async Task<byte[]?> ReadAsync(
        ScimProvisioningScope scope,
        string key,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var storageKey = StorageKey(scope, key);

            return await _context
                .Set<ScimCursorReference>()
                .AsNoTracking()
                .Where(row => row.StorageKey == storageKey)
                .Select(row => row.ProtectedState)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    private void EnsureIndependentCommit()
    {
        _context
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        if (_context.Database.CurrentTransaction is not null
            || Transaction.Current is not null)
        {
            throw Unavailable();
        }
    }

    private static string StorageKey(
        ScimProvisioningScope scope,
        string key
    ) => ScimIdentityReservation.KeyFor(
        scope.TenantId,
        scope.SourceId,
        ScimIdentityReservation.KeyFor(scope.ActorId, key, "cursor-v1"));

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The continuation store is unavailable.");
}
