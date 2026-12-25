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

        return await ScimCleanup
            .RunAsync(
                _context,
                statementCancellationToken => _context
                    .Set<ScimCursorReference>()
                    .Where(row => row.ExpiresUtcTicks <= deadline)
                    .ExecuteDeleteAsync(statementCancellationToken),
                cancellationToken)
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
        try
        {
            await PurgeOldestAsync(cancellationToken)
                .ConfigureAwait(false);

            await ScimIndependentCommit
                .InsertAsync<ScimCursorReference>(
                    _context,
                    [
                        (nameof(ScimCursorReference.StorageKey), StorageKey(scope, key)),
                        (nameof(ScimCursorReference.ExpiresUtcTicks), expiresAt.UtcTicks),
                        (nameof(ScimCursorReference.ProtectedState), protectedState),
                    ],
                    cancellationToken)
                .ConfigureAwait(false);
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

    /// <summary>Removes the oldest expired references, at most as many as one write may remove.</summary>
    private async Task PurgeOldestAsync(
        CancellationToken cancellationToken
    )
    {
        var deadline = _clock.GetUtcNow()
            .UtcTicks;

        var rows = _context.Set<ScimCursorReference>();
        var keys = await rows
            .Where(row => row.ExpiresUtcTicks <= deadline)
            .OrderBy(row => row.ExpiresUtcTicks)
            .ThenBy(row => row.StorageKey)
            .Select(row => row.StorageKey)
            .Take(ScimIndependentCommit.ExpiredRowsPerWrite)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);

        if (keys.Length > 0)
        {
            await ScimCleanup
                .RunAsync(
                    _context,
                    statementCancellationToken => rows
                        .Where(row => keys.Contains(row.StorageKey) && row.ExpiresUtcTicks <= deadline)
                        .ExecuteDeleteAsync(statementCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private void EnsureIndependentCommit()
    {
        if (!ScimIndependentCommit.IsPossible(_context))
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
