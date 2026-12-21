using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

internal sealed class ScimPrivateVault : IAsyncDisposable
{
    private readonly ScimSqliteInventory _inventory;

    private ScimPrivateVault(
        ScimSqliteInventory inventory,
        IScimPrivateUniquenessAuthority? authority
    )
    {
        _inventory = inventory;
        Protection = new ScimCustomAttributeProtection(new EphemeralDataProtectionProvider());
        Writer = new EfScimStore<DbContext>(
            inventory.Db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [],
            customProtection: Protection,
            privateUniqueness: authority);
    }

    internal DbContext Db => _inventory.Db;
    internal DbContextOptions Options => _inventory.Options;
    internal ScimCustomAttributeProtection Protection { get; }
    internal EfScimStore<DbContext> Writer { get; }

    public ValueTask DisposeAsync() => _inventory.DisposeAsync();

    internal static Task<ScimPrivateVault> OpenAsync(
        CancellationToken cancellationToken
    ) => OpenAsync(string.Empty, null, cancellationToken);

    internal static async Task<ScimPrivateVault> OpenAsync(
        string tablePrefix,
        IScimPrivateUniquenessAuthority? authority,
        CancellationToken cancellationToken
    ) => new(await ScimSqliteInventory.OpenAsync(tablePrefix, cancellationToken), authority);

    internal async Task<byte[]> EnvelopeAsync(
        CancellationToken cancellationToken
    ) => (await Db
        .Set<ScimPrivateAttributeRecord>()
        .AsNoTracking()
        .SingleAsync(cancellationToken)).Envelope;

    internal async Task<Dictionary<string, JsonElement>> StoredAsync(
        ScimCustomAttributeBinding binding,
        CancellationToken cancellationToken
    ) => Assert.IsType<Dictionary<string, JsonElement>>(
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            Protection.Unprotect(binding, await EnvelopeAsync(cancellationToken))),
        exactMatch: false);

    internal Task<int> JournalCountAsync(
        CancellationToken cancellationToken
    ) => _inventory.JournalCountAsync(cancellationToken);
}
