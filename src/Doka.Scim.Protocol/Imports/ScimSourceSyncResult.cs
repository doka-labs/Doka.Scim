namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     Outcome of one row, identified by its position in the file, or of one removed resource, which has no position.
/// </summary>
/// <param name="Kind">The resource kind.</param>
/// <param name="Position">The one-based position of the row in the file, or null for a removal.</param>
/// <param name="ResourceId">The SCIM id of the affected resource, or null when no resource was identified.</param>
/// <param name="Outcome">The outcome.</param>
[PublicAPI]
public sealed record ScimSourceSyncResult(
    ScimSourceSyncKind Kind,
    long? Position,
    string? ResourceId,
    ScimSourceSyncOutcome Outcome
);
