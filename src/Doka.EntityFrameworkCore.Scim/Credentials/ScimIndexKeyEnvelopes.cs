namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Maintains existing operational index key envelopes in a trusted host maintenance context.</summary>
[PublicAPI]
public static class ScimIndexKeyEnvelopes
{
    /// <summary>Rewraps an existing operational key at its expected revision. A stale revision throws
    /// DbUpdateConcurrencyException.</summary>
    /// <remarks>The single compare-and-swap update joins the host context's current transaction, if present.</remarks>
    public static async Task<long> RewrapAsync(
        DbContext context,
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        long expectedRevision,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(protection);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedRevision);
        var query = Select(context, binding);
        var current = await RequireAsync(query, binding, cancellationToken)
            .ConfigureAwait(false);

        if (current.Revision != expectedRevision)
        {
            throw Conflict();
        }

        var next = checked(expectedRevision + 1);
        var original = IScimIndexKeyProtection.OpenForUse(protection, binding, current.Envelope);
        byte[] wrapped;
        try
        {
            wrapped = protection.Rewrap(binding, current.Envelope);
            VerifyRecoverable(protection, binding, wrapped, original);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(original);
        }

        var count = await query
            .Where(row => row.Revision == expectedRevision)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Envelope, wrapped)
                    .SetProperty(row => row.Revision, next),
                cancellationToken)
            .ConfigureAwait(false);

        if (count != 1)
        {
            throw Conflict();
        }

        return next;
    }

    internal static async Task<byte[]> OpenAsync(
        DbContext context,
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        CancellationToken cancellationToken
    )
    {
        var row = await RequireAsync(Select(context, binding), binding, cancellationToken)
            .ConfigureAwait(false);

        return IScimIndexKeyProtection.OpenForUse(protection, binding, row.Envelope);
    }

    internal static void StageNew(
        DbContext context,
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        int keySizeInBytes
    ) => CryptographicOperations.ZeroMemory(StageNewForUse(context, protection, binding, keySizeInBytes));

    /// <summary>Returns whether a committed key exists for the binding.</summary>
    internal static Task<bool> ExistsAsync(
        DbContext context,
        ScimIndexKeyBinding binding,
        CancellationToken cancellationToken
    ) => Select(context, binding)
        .AnyAsync(cancellationToken);

    /// <summary>Opens the key of a binding, or returns null when none is stored yet.</summary>
    internal static async Task<byte[]?> TryOpenAsync(
        DbContext context,
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        CancellationToken cancellationToken
    )
    {
        // WHY: A key staged earlier in the same unit is not saved yet, so the query would not see it; the completion
        // of an asynchronous write reads the carriers that write keyed with it.
        var storageKey = StorageKey(binding);
        if (context
                .Set<ScimIndexKeyEnvelope>()
                .Local
                .FirstOrDefault(row => row.StorageKey == storageKey) is { } staged)
        {
            return IScimIndexKeyProtection.OpenForUse(protection, binding, staged.Envelope);
        }

        var exists = await Select(context, binding)
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false);

        return exists
            ? await OpenAsync(context, protection, binding, cancellationToken)
                .ConfigureAwait(false)
            : null;
    }

    /// <summary>
    ///     Opens the key of a binding, or stages the first one while no stored value depends on it. The caller erases
    ///     the returned key.
    /// </summary>
    /// <remarks>
    ///     WHY: Values tagged with a lost key cannot be compared with values tagged with a new one, so a new key would
    ///     admit duplicates without an error. Only the original key row, restored from a backup, repairs this.
    /// </remarks>
    /// <param name="context">The context whose transaction receives a new key.</param>
    /// <param name="protection">The protection that wraps the key.</param>
    /// <param name="binding">The binding of the key.</param>
    /// <param name="keySizeInBytes">The size of a new key.</param>
    /// <param name="dependents">The stored values that were derived with the key.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    internal static async Task<byte[]> OpenOrStageAsync<TDependent>(
        DbContext context,
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        int keySizeInBytes,
        IQueryable<TDependent> dependents,
        CancellationToken cancellationToken
    )
    {
        if (await TryOpenAsync(context, protection, binding, cancellationToken)
                .ConfigureAwait(false) is { } stored)
        {
            return stored;
        }

        if (!await dependents
            .AnyAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return StageNewForUse(context, protection, binding, keySizeInBytes);
        }

        // WHY: A concurrent writer can commit the first key together with its values between the two queries.
        return await TryOpenAsync(context, protection, binding, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Missing();
    }

    /// <summary>Creates the refusal for stored values whose operational key row is gone.</summary>
    internal static ScimProtocolException Missing() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The operational index key of stored values is missing and must be restored.");

    /// <summary>Stages a new key in the current transaction and returns it for use; the caller erases it.</summary>
    internal static byte[] StageNewForUse(
        DbContext context,
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        int keySizeInBytes
    )
    {
        ArgumentNullException.ThrowIfNull(protection);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(keySizeInBytes);
        var session = context.GetService<ScimCreateSession>();
        session.RequireStagingTransaction(context);
        var storageKey = StorageKey(binding);
        var operationalKey = RandomNumberGenerator.GetBytes(keySizeInBytes);
        byte[] wrapped;
        try
        {
            wrapped = IScimIndexKeyProtection.ProtectForStorage(protection, binding, operationalKey);
            VerifyRecoverable(protection, binding, wrapped, operationalKey);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(operationalKey);
            throw;
        }

        session.Approve(
            context.Add(
                new ScimIndexKeyEnvelope
                {
                    StorageKey = storageKey,
                    Binding = JsonSerializer.Serialize(binding),
                    Envelope = wrapped,
                    Revision = 1,
                }));

        return operationalKey;
    }

    private static IQueryable<ScimIndexKeyEnvelope> Select(
        DbContext context,
        ScimIndexKeyBinding binding
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        var key = StorageKey(binding);

        return context
            .Set<ScimIndexKeyEnvelope>()
            .AsNoTracking()
            .Where(row => row.StorageKey == key);
    }

    private static string StorageKey(
        ScimIndexKeyBinding binding
    )
    {
        ArgumentNullException.ThrowIfNull(binding);
        var inventory = ScimIdentityReservation.KeyFor(binding.Installation, binding.Tenant, binding.Source);
        var role = ScimIdentityReservation.KeyFor(binding.Index, binding.ConstructionVersion, binding.KeyPurpose);

        return ScimIdentityReservation.KeyFor(inventory, role, binding.KeyId);
    }

    private static async Task<ScimIndexKeyEnvelope> RequireAsync(
        IQueryable<ScimIndexKeyEnvelope> query,
        ScimIndexKeyBinding binding,
        CancellationToken cancellationToken
    )
    {
        var row = await query
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (row is null
            || JsonSerializer.Deserialize<ScimIndexKeyBinding>(row.Binding) != binding)
        {
            throw new InvalidOperationException("The required operational index key is unavailable for its binding.");
        }

        EnsureEnvelope(row.Envelope);

        return row;
    }

    private static void EnsureEnvelope(
        byte[] wrapped
    )
    {
        if (wrapped is not { Length: > 0 })
        {
            throw new CryptographicException("Missing protected operational index key material.");
        }
    }

    private static void VerifyRecoverable(
        IScimIndexKeyProtection protection,
        ScimIndexKeyBinding binding,
        byte[] envelope,
        byte[] expected
    )
    {
        EnsureEnvelope(envelope);
        if (CryptographicOperations.FixedTimeEquals(envelope, expected))
        {
            CryptographicOperations.ZeroMemory(envelope);
            throw new CryptographicException("The protection service returned unwrapped operational key material.");
        }

        var recovered = IScimIndexKeyProtection.OpenForUse(protection, binding, envelope);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(recovered, expected))
            {
                throw new CryptographicException("The envelope does not recover the assigned operational index key.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recovered);
        }
    }

    private static DbUpdateConcurrencyException Conflict()
        => new("The operational index key envelope revision changed.");
}
