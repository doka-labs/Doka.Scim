namespace Doka.AspNetCore.Scim.Hosting;

internal enum ScimAuditRoute
{
    // WHY: Endpoints without route metadata resolve to this zero value when the audit filter reads it.
    // ReSharper disable once UnusedMember.Global
    Ordinary,
    Collection,
    Search,
    Bulk,
}
