namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore
{
    internal const int IrkTagKeyBytes = 32;

    internal static string BluetoothSchema { get; } = ScimDeviceSchemas.DeviceExtensions
        .Single(item => item.TryGetAttribute(ScimAttributeNames.Irk, out _))
        .Id;

    /// <summary>Claims the device's identity resolving key within its tenant.</summary>
    /// <remarks>
    ///     WHY: RFC 9944 section 7.1.1 calls the IRK unique to each device, and it is kept in protected storage, so
    ///     the claim carries a keyed tag of its 16 key bytes instead of the key. The tag key is an operational index
    ///     key of the tenant, wrapped by the host key ring; a host codec only changes how the key is written, not the
    ///     bytes that are compared.
    ///     https://www.rfc-editor.org/rfc/rfc9944#section-7.1.1
    /// </remarks>
    private async Task StageManufacturerClaimsAsync(
        DbContext db,
        ScimResourceRecord resource,
        JsonObject effective,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        if (effective[BluetoothSchema]?[ScimAttributeNames.Irk]
                ?.GetValue<string>() is not { } text)
        {
            return;
        }

        var irk = new byte[16];
        var key = Array.Empty<byte>();
        try
        {
            Decode(text, irk);
            key = await IrkTagKeyAsync(db, resource.TenantId, cancellationToken)
                .ConfigureAwait(false);

            var tag = HMACSHA256.HashData(key, irk);
            var claim = ScimIdentityReservation.KeyFor(
                ScimDeviceUniqueness.Domain(resource.TenantId),
                ScimAttributeNames.Irk,
                Convert.ToHexString(tag));

            if (!session.PrivateAttributeClaims.TryGetValue(resource.StorageKey, out var claims))
            {
                session.PrivateAttributeClaims[resource.StorageKey] =
                    claims = new HashSet<string>(StringComparer.Ordinal);
            }

            claims.Add(claim);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(irk);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private void Decode(
        string text,
        Span<byte> irk
    )
    {
        bool decoded;
        if (_irkCodec is null)
        {
            decoded = text.Length == 32
                && Convert.FromHexString(text, irk, out _, out var count) == OperationStatus.Done
                && count == 16;
        }
        else
        {
            try
            {
                decoded = _irkCodec.Decode(text, irk) == 16;
            }

            // WHY: Codec exceptions can carry key material in their messages or inner exceptions, so every failure
            // is replaced by the configuration failure.
            catch
            {
                throw ConfigurationFailure();
            }
        }

        if (!decoded)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "The assigned credential is incompatible with the configured comparison format.");
        }
    }

    internal static ScimIndexKeyBinding IrkTagKeyBinding(
        string tenantId
    ) => new(
        "doka-scim",
        tenantId,
        "tenant",
        "device-irk",
        "1",
        "irk-tag",
        "1");

    private async Task<byte[]> IrkTagKeyAsync(
        DbContext db,
        string tenantId,
        CancellationToken cancellationToken
    )
    {
        var protection = IndexKeys
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "A unique identity resolving key requires the registered index key protection.");

        // WHY: A write that reached here without the committed key runs inside a host-owned transaction; it creates
        // the key in that transaction.
        return await ScimIndexKeyEnvelopes
            .OpenOrStageAsync(
                db,
                protection,
                IrkTagKeyBinding(tenantId),
                IrkTagKeyBytes,
                StoredIrks(db, tenantId),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Selects the identity resolving keys of the tenant, whose claims carry tags of its key.</summary>
    internal static IQueryable<ScimDeviceCredentialRecord> StoredIrks(
        DbContext db,
        string tenantId
    ) => db
        .Set<ScimDeviceCredentialRecord>()
        .AsNoTracking()
        .Where(record => record.SchemaId == BluetoothSchema
            && record.Attribute == ScimAttributeNames.Irk
            && db
                .Set<ScimResourceRecord>()
                .Any(resource => resource.StorageKey == record.StorageKey && resource.TenantId == tenantId));
}
