namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Encrypts the changed paths and retained values of Device and EndpointApp journal entries with the host key
///     ring.
/// </summary>
/// <remarks>
///     WHY: RFC 9944 section 8.6 says SCIM logs SHOULD be encrypted on disk, because they reveal which devices are on
///     a network and what they carry. The paths and values describe the device; the identifiers the journal is
///     looked up and ordered by stay readable. Each part is bound to its tenant, source, resource, revision and role,
///     so a sealed part cannot be moved to another entry or column.
///     https://www.rfc-editor.org/rfc/rfc9944#section-8.6
/// </remarks>
internal sealed class ScimJournalProtection
{
    internal const string Paths = "paths";
    internal const string Values = "values";
    private const string Purpose = "Doka.Scim.Journal.Device.v1";

    private readonly IDataProtectionProvider? _provider;

    internal ScimJournalProtection(
        IDataProtectionProvider? provider
    )
    {
        _provider = provider;
    }

    private static bool Applies(
        string baseSchemaId
    ) => baseSchemaId == ScimDeviceSchemas.Device.Id || baseSchemaId == ScimDeviceSchemas.EndpointApp.Id;

    internal string? Seal(
        string baseSchemaId,
        ScimProvisioningScope scope,
        string resourceId,
        long revision,
        string part,
        string? value
    ) => value is null
        ? null
        : SealText(baseSchemaId, scope, resourceId, revision, part, value);

    internal string SealText(
        string baseSchemaId,
        ScimProvisioningScope scope,
        string resourceId,
        long revision,
        string part,
        string value
    ) => Applies(baseSchemaId)
        ? Protector(scope.TenantId, scope.SourceId, resourceId, revision, part)
            .Protect(value)
        : value;

    internal string Open(
        string baseSchemaId,
        string tenantId,
        string sourceId,
        string resourceId,
        long revision,
        string part,
        string stored
    ) => Applies(baseSchemaId)
        ? Protector(tenantId, sourceId, resourceId, revision, part)
            .Unprotect(stored)
        : stored;

    private IDataProtector Protector(
        string tenantId,
        string sourceId,
        string resourceId,
        long revision,
        string part
    ) => (_provider
        ?? throw new ScimProtocolException(
            ScimHttpStatusCodes.ServiceUnavailable,
            null,
            "Journal protection is unavailable.")).CreateRetainedProtector(
        Purpose,
        tenantId,
        sourceId,
        resourceId,
        revision.ToString(CultureInfo.InvariantCulture),
        part);
}
