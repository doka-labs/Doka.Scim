namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     Outcome of one row, identified by its position in the file, or of one removed resource, which has no position.
/// </summary>
/// <param name="Kind">The resource kind.</param>
/// <param name="Position">
///     The one-based position of the row in the file, or null for a removal and for unreadable records whose position
///     the reader cannot name.
/// </param>
/// <param name="ResourceId">
///     The SCIM id of the affected resource, or null when no resource was identified and in the report of a blocked
///     run.
/// </param>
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
    ///     Gets the number of fields a complete run of an extra source planned to clear and left alone, because another
    ///     writer took them over since the plan.
    /// </summary>
    public int KeptFields { get; init; }

    /// <summary>
    ///     Gets the outcome of the first write of a Group record whose second write failed or never ran, or null. The
    ///     first write is stored; the second one adds the members that are Groups of the same file.
    /// </summary>
    public ScimSourceSyncOutcome? CommittedOutcome { get; init; }

    /// <summary>
    ///     Gets the code of the failure: the code of the reader for an unreadable record, or the SCIM error keyword of
    ///     a refused one; null when there is none. It never contains a value of the file.
    /// </summary>
    public string? ErrorCode { get; init; }
}
