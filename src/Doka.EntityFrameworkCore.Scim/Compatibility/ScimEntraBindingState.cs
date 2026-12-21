namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for a host-generated EF model of source-scoped Entra compatibility bindings.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimEntraBindingState : IScimStorageMetadata
{
    internal ScimEntraBindingState(
        string storageKey
    )
    {
        StorageKey = storageKey;
    }

    internal string StorageKey { get; init; }
    internal long Revision { get; set; }
    internal long Fence { get; set; }
    internal string Bindings { get; set; } = "";

    internal static string Key(
        ScimProvisioningScope scope
    ) => ScimJournalInventory.Key(scope);

    internal static string Binding(
        string key
    ) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private static IQueryable<ScimEntraBindingState> State(
        DbContext db,
        ScimProvisioningScope scope
    )
    {
        var key = Key(scope);

        return db
            .Set<ScimEntraBindingState>()
            .Where(row => row.StorageKey == key);
    }

    internal static async Task LockAsync(
        DbContext db,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        // WHY: Acquire the inventory write lock before reading any resource or profile state in the serializable
        // transaction.
        await State(db, scope)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.Fence, row => row.Fence + 1),
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<string?> ActiveAsync(
        DbContext db,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    ) => await State(db, scope)
        .AsNoTracking()
        .Select(row => row.Bindings)
        .SingleOrDefaultAsync(cancellationToken)
        .ConfigureAwait(false);

    internal static async Task RequireRequestedAsync(
        DbContext db,
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    )
    {
        if (scope.EntraConnectionId is { } binding
            && !Contains(
                await ActiveAsync(db, scope, cancellationToken)
                    .ConfigureAwait(false),
                binding))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The configured SCIM compatibility binding is unavailable.");
        }
    }

    internal static bool Contains(
        string? bindings,
        string binding
    ) => bindings
            ?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains(Binding(binding), StringComparer.Ordinal)
        == true;
}
