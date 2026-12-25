namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     Outcome of one row, identified by its position in the file, or of one removed resource, which has no position.
/// </summary>
/// <param name="Kind">The resource kind.</param>
/// <param name="Position">
///     The one-based position of the row in the file, or null for a removal and for unreadable records whose position
///     the reader cannot name.
/// </param>
/// <param name="ResourceId">The SCIM id of the affected resource, or null when no resource was identified.</param>
/// <param name="Outcome">The outcome.</param>
[PublicAPI]
public sealed record ScimSourceSyncResult(
    ScimSourceSyncKind Kind,
    long? Position,
    string? ResourceId,
    ScimSourceSyncOutcome Outcome
)
{
    /// <summary>
    ///     Gets the id of the last operation that wrote the row, as its journal entry names it, or null when nothing
    ///     was written.
    /// </summary>
    public string? OperationId { get; init; }

    /// <summary>
    ///     Gets the code of the failure: the code of the reader for an unreadable record, or the SCIM error keyword of
    ///     a refused one; null when there is none. It never contains a value of the file.
    /// </summary>
    public string? ErrorCode { get; init; }
}
