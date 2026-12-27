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
        Guid claim,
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
                            (nameof(ScimIdempotencyReservation.Claim), Text(claim)),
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
                // which the read returns, or failed for another reason, which the read reports as unavailable. An
                // insert whose confirmation was lost is recognized by its claim.
            }

            var held = await Rows()
                .AsNoTracking()
                .Where(row => row.StorageKey == key && row.ExpiresUtcTicks > now)
                .Select(row => new
                {
                    row.Claim,
                    row.Fingerprint,
                    row.Status,
                    row.ResourceId,
                    row.ProblemCode,
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (held?.Claim == Text(claim))
            {
                return null;
            }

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

    public async Task<bool> CompleteAsync(
        string key,
        Guid claim,
        ScimIdempotencyReceipt receipt,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(receipt);
        EnsureIndependentCommit();
        try
        {
            var completed = await Open(key, claim)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, receipt.Status)
                        .SetProperty(row => row.ResourceId, receipt.ResourceId)
                        .SetProperty(row => row.ProblemCode, receipt.ProblemCode),
                    cancellationToken)
                .ConfigureAwait(false);

            if (completed == 1)
            {
                return true;
            }

            // WHY: A retry of the execution strategy meets the receipt its first attempt already stored.
            var text = Text(claim);

            return await Rows()
                .AnyAsync(
                    row => row.StorageKey == key
                        && row.Claim == text
                        && row.Status == receipt.Status
                        && row.ResourceId == receipt.ResourceId
                        && row.ProblemCode == receipt.ProblemCode,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    public async Task<bool> ReleaseAsync(
        string key,
        Guid claim,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        EnsureIndependentCommit();
        try
        {
            return await Open(key, claim)
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false)
                == 1;
        }
        catch (DbException)
        {
            throw Unavailable();
        }
    }

    private DbSet<ScimIdempotencyReservation> Rows() => _context.Set<ScimIdempotencyReservation>();

    /// <summary>The one reservation of the key that carries the claim, while it has no receipt.</summary>
    private IQueryable<ScimIdempotencyReservation> Open(
        string key,
        Guid claim
    )
    {
        var text = Text(claim);

        return Rows()
            .Where(row => row.StorageKey == key && row.Claim == text && row.Status == null);
    }

    private static string Text(
        Guid claim
    ) => claim.ToString("N", CultureInfo.InvariantCulture);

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
