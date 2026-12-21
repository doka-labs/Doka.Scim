namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class EfScimIdempotencyStore<TContext> : IScimIdempotencyStore
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly TContext _context;

    public EfScimIdempotencyStore(
        TContext context,
        TimeProvider clock
    )
    {
        _context = context;
        _clock = clock;
    }

    public async Task<ScimIdempotencyEntry?> ReserveAsync(
        string key,
        byte[] fingerprint,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(fingerprint);
        EnsureIndependentCommit();
        var now = _clock.GetUtcNow()
            .UtcTicks;

        try
        {
            await Rows()
                .Where(row => row.ExpiresUtcTicks <= now)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await InsertAsync(key, fingerprint, expiresAt, cancellationToken)
                    .ConfigureAwait(false);

                return null;
            }
            catch (DbException)
            {
                // WHY: The primary key admits one reservation per key; a failed insert either met the holder,
                // which the read returns, or failed for another reason, which the read reports as unavailable.
            }

            var held = await Rows()
                .AsNoTracking()
                .Where(row => row.StorageKey == key && row.ExpiresUtcTicks > now)
                .Select(row => new
                {
                    row.Fingerprint,
                    row.Answer,
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return held is null
                ? throw Unavailable()
                : new ScimIdempotencyEntry(held.Fingerprint, held.Answer);
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    public async Task CompleteAsync(
        string key,
        byte[] answer,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(answer);
        EnsureIndependentCommit();
        try
        {
            await Rows()
                .Where(row => row.StorageKey == key && row.Answer == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Answer, answer), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    public async Task ReleaseAsync(
        string key,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        EnsureIndependentCommit();
        try
        {
            await Rows()
                .Where(row => row.StorageKey == key && row.Answer == null)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    private DbSet<ScimIdempotencyReservation> Rows() => _context.Set<ScimIdempotencyReservation>();

    /// <summary>Inserts the reservation with one statement that commits on its own.</summary>
    private async Task InsertAsync(
        string key,
        byte[] fingerprint,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    )
    {
        var entity = _context.Model.RequiredEntityType(typeof(ScimIdempotencyReservation));
        var table = StoreObjectIdentifier.Table(entity.RequiredTableName(), entity.GetSchema());
        var sql = _context.GetService<ISqlGenerationHelper>();
        var target = sql.DelimitIdentifier(table.Name, table.Schema);

        string Column(
            string property
        ) => sql.DelimitIdentifier(
            entity
                .GetProperty(property)
                .RequiredColumnName(table));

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

            var storage = Bind("key", key);
            var expires = Bind("expires", expiresAt.UtcTicks);
            var print = Bind("fingerprint", fingerprint);
            command.CommandText = $"INSERT INTO {target} ({Column(nameof(ScimIdempotencyReservation.StorageKey))}, "
                + $"{Column(nameof(ScimIdempotencyReservation.ExpiresUtcTicks))}, "
                + $"{Column(nameof(ScimIdempotencyReservation.Fingerprint))}) VALUES ({storage}, {expires}, {print})";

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

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The idempotency store is unavailable.");
}
