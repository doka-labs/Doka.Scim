namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Validates device credentials against the complete effective source document, then stores their sealed
/// values.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class ScimDeviceCredentialStore
{
    private static readonly ConditionalWeakTable<ScimResourceTypeDefinition, Dictionary<string, Field>>
        s_writeOnlyFields = new();

    private readonly IScimCustomFieldDisclosure? _customDisclosure;
    private readonly IScimDeviceCredentialDisclosure? _disclosure;
    private readonly IScimEndpointAuthenticationPolicy? _endpoints;
    private readonly IScimEnterpriseEndpointResolver? _enterpriseEndpoints;
    private readonly IScimManufacturerIrkCodec? _irkCodec;
    private readonly IScimDeviceCredentialProtection? _protection;
    private readonly IScimFdoVoucherProcessor? _vouchers;

    /// <summary>Creates the store from the services that the host configured.</summary>
    /// <param name="protection">Seals the credentials. Without it a write that carries a credential fails.</param>
    /// <param name="vouchers">
    ///     Processes FDO vouchers. Without it a write that carries a voucher returns HTTP 503.
    /// </param>
    /// <param name="disclosure">
    ///     Decides per actor which credentials a response may contain. Without it no credential can be queried.
    /// </param>
    /// <param name="endpoints">
    ///     Chooses how an EndpointApp authenticates. Without it the accepted certificate information decides.
    /// </param>
    /// <param name="enterpriseEndpoints">
    ///     Assigns the service URLs of a Device. Without it a Device that needs one returns HTTP 503.
    /// </param>
    /// <param name="deletion">
    ///     Decides about Device references of a deleted EndpointApp. Without it the references stay.
    /// </param>
    /// <param name="customDisclosure">
    ///     Decides which sensitive custom fields a response may contain. Without it none is released.
    /// </param>
    /// <param name="indexKeys">Protects the key of the lookup digests.</param>
    /// <param name="irkCodec">
    ///     Reads vendor spellings of an IRK. Without it only the standard spelling counts for uniqueness.
    /// </param>
    public ScimDeviceCredentialStore(
        IScimDeviceCredentialProtection? protection = null,
        IScimFdoVoucherProcessor? vouchers = null,
        IScimDeviceCredentialDisclosure? disclosure = null,
        IScimEndpointAuthenticationPolicy? endpoints = null,
        IScimEnterpriseEndpointResolver? enterpriseEndpoints = null,
        IScimEnterpriseReferenceDeletion? deletion = null,
        IScimCustomFieldDisclosure? customDisclosure = null,
        IScimIndexKeyProtection? indexKeys = null,
        IScimManufacturerIrkCodec? irkCodec = null
    )
    {
        _protection = protection;
        _vouchers = vouchers;
        _disclosure = disclosure;
        _endpoints = endpoints;
        _enterpriseEndpoints = enterpriseEndpoints;
        _customDisclosure = customDisclosure;
        IndexKeys = indexKeys;
        _irkCodec = irkCodec;
        ReferenceDeletion = deletion;
    }

    /// <summary>Gets the disclosure host of a path that runs only after the caller found it configured.</summary>
    private IScimCustomFieldDisclosure CustomDisclosure => _customDisclosure
        ?? throw new InvalidOperationException("Sensitive custom fields are released only with a disclosure host.");

    internal static ScimDeviceCredentialStore Unconfigured { get; } = new();

    internal IScimIndexKeyProtection? IndexKeys { get; }

    internal bool CanQuery(
        ScimIdentitySearchRequest request,
        string schema,
        string attribute
    ) => _disclosure?.CanQuery(request.Scope, schema, attribute, request.AllowedIds) == true;

    internal static async Task<HashSet<string>> GetAssignedPathsAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    )
    {
        if (type.BaseSchema.Id != ScimDeviceSchemas.Device.Id)
        {
            return [];
        }

        var storage = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id);
        var existing = await db
            .Set<ScimDeviceCredentialRecord>()
            .AsNoTracking()
            .Where(row => row.StorageKey == storage && !row.Returnable)
            .Select(row => new
            {
                row.SchemaId,
                row.Attribute,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return existing
            .Select(row => Pointer(row.SchemaId, row.Attribute))
            .ToHashSet(StringComparer.Ordinal);
    }

    internal static async Task StageDeleteAsync(
        DbContext db,
        ScimResourceRecord resource,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var existing = await db
            .Set<ScimDeviceCredentialRecord>()
            .AsTracking()
            .Where(row => row.StorageKey == resource.StorageKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < existing.Count; index++)
        {
            var row = existing[index];
            if (IsVoucher(row.SchemaId, row.Attribute))
            {
                await ScimFdoOwnerRegistration
                    .WithdrawVoucherAsync(db, session, resource, row.AssignmentId, cancellationToken)
                    .ConfigureAwait(false);
            }

            session.Approve(db.Remove(row));
        }
    }

    private byte[] Seal(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        Field field,
        JsonElement value
    )
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        try
        {
            var protectedValue = _protection?.Protect(Binding(scope, resource, field), bytes);
            if (protectedValue is null
                || protectedValue.Length == 0
                || bytes
                    .AsSpan()
                    .SequenceEqual(protectedValue))
            {
                throw ConfigurationFailure();
            }

            return protectedValue;
        }

        // WHY: Protection exceptions can carry credential material in their messages or inner exceptions, so every
        // failure is reported as the configuration failure.
        catch
        {
            throw ConfigurationFailure();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private JsonNode? Open(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        Field field,
        ScimDeviceCredentialRecord row
    )
    {
        byte[]? bytes = null;
        try
        {
            bytes = _protection?.Unprotect(Binding(scope, resource, field), row.Ciphertext)
                ?? throw ConfigurationFailure();

            return JsonNode.Parse(bytes);
        }

        // WHY: Protection exceptions can carry credential material in their messages or inner exceptions, so every
        // failure is reported as the configuration failure.
        catch
        {
            throw ConfigurationFailure();
        }
        finally
        {
            if (bytes is not null)
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }

    private static ScimDeviceCredentialBinding Binding(
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        Field field
    ) => new(scope.TenantId, scope.SourceId, resource.Id, field.SchemaId, field.Name);

    private static void Authorize(
        ScimProvisioningScope scope,
        Field field
    )
    {
        if (!scope.CanWriteField(field.SchemaId, field.Name))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The requested attribute change is not permitted.");
        }
    }

    private static bool IsVoucher(
        string schema,
        string name
    ) => name == ScimAttributeNames.FdoVoucher && schema == ScimSchemaUris.FidoDeviceOnboard;

    private static string Pointer(
        string schema,
        string name
    ) => "/" + ScimJsonPointer.Escape(schema) + "/" + name;

    private static ScimProtocolException InvalidValue() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "The device credential configuration is invalid.");

    private static ScimProtocolException ConfigurationFailure() => new(
        ScimHttpStatusCodes.InternalServerError,
        null,
        "The authoritative device credential cannot be processed.");

    private sealed record Field(
        string SchemaId,
        string Name
    )
    {
        internal string Path => Pointer(SchemaId, Name);
    }
}
