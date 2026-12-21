namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Scopes the unique Device attributes of RFC 9944 to the tenant.</summary>
/// <remarks>
///     WHY: RFC 9944 marks the MAC addresses and the IRK unique by the manufacturer and the enterprise endpoints
///     unique by the enterprise. The provider is the enterprise's system and holds every source of a tenant, so one
///     value belongs to one Device of the tenant, whichever source wrote it.
///     https://www.rfc-editor.org/rfc/rfc9944#section-7.1.1
///     https://www.rfc-editor.org/rfc/rfc9944#section-7.6.1
/// </remarks>
internal static class ScimDeviceUniqueness
{
    internal static bool IsTenantWide(
        string schemaId
    ) => ScimDeviceSchemas.DeviceExtensions.Any(schema => schema.Id == schemaId);

    internal static string Domain(
        string tenantId
    ) => ScimIdentityReservation.KeyFor(tenantId, string.Empty, "device-uniqueness-v1");
}
