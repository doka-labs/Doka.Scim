namespace Doka.Scim.Protocol.Discovery;

/// <summary>Effective pagination settings safe to disclose. Null optional values are omitted.</summary>
[PublicAPI]
public sealed record ScimPaginationCapabilities(
    bool Cursor,
    bool Index,
    string? DefaultPaginationMethod,
    int? DefaultPageSize,
    int? MaxPageSize,
    int? CursorTimeoutSeconds
);
