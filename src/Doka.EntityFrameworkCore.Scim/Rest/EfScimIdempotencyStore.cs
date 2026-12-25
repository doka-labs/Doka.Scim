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
            await PurgeAsync(key, now, cancellationToken)
                .ConfigureAwait(false);

            try
            {
                await ScimIndependentCommit
                    .InsertAsync<ScimIdempotencyReservation>(
                        _context,
                        [
                            (nameof(ScimIdempotencyReservation.StorageKey), key),
                            (nameof(ScimIdempotencyReservation.ExpiresUtcTicks), expiresAt.UtcTicks),
                            (nameof(ScimIdempotencyReservation.Fingerprint), fingerprint),
                        ],
                        cancellationToken)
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
                    row.Status,
                    row.ResourceId,
                    row.ProblemCode,
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return held is null
                ? throw Unavailable()
                : new ScimIdempotencyEntry(
                    held.Fingerprint,
                    held.Status is { } status
                        ? new ScimIdempotencyReceipt(status, held.ResourceId, held.ProblemCode)
                        : null);
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    public async Task CompleteAsync(
        string key,
        ScimIdempotencyReceipt receipt,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(receipt);
        EnsureIndependentCommit();
        try
        {
            await Rows()
                .Where(row => row.StorageKey == key && row.Status == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, receipt.Status)
                        .SetProperty(row => row.ResourceId, receipt.ResourceId)
                        .SetProperty(row => row.ProblemCode, receipt.ProblemCode),
                    cancellationToken)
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
                .Where(row => row.StorageKey == key && row.Status == null)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    private DbSet<ScimIdempotencyReservation> Rows() => _context.Set<ScimIdempotencyReservation>();

    /// <summary>Removes the expired reservation of the key and the oldest of the other expired ones.</summary>
    private async Task PurgeAsync(
        string key,
        long now,
        CancellationToken cancellationToken
    )
    {
        var expired = await Rows()
            .Where(row => row.ExpiresUtcTicks <= now)
            .OrderBy(row => row.ExpiresUtcTicks)
            .ThenBy(row => row.StorageKey)
            .Select(row => row.StorageKey)
            .Take(ScimIndependentCommit.ExpiredRowsPerWrite)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: The expired reservation of the key itself must go in any case, or its insert would meet it.
        var keys = expired
            .Append(key)
            .ToArray();

        await ScimCleanup
            .RunAsync(
                _context,
                statementCancellationToken => Rows()
                    .Where(row => keys.Contains(row.StorageKey) && row.ExpiresUtcTicks <= now)
                    .ExecuteDeleteAsync(statementCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private void EnsureIndependentCommit()
    {
        if (!ScimIndependentCommit.IsPossible(_context))
        {
            throw Unavailable();
        }
    }

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The idempotency store is unavailable.");
}
