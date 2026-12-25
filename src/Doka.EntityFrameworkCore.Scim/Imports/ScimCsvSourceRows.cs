namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The records of a CSV source file and the records that could not be read.</summary>
/// <param name="Rows">The readable records with their one-based record numbers.</param>
/// <param name="Unread">
///     The records not read or not selectable with their error codes, at least one for an incomplete parse.
/// </param>
[PublicAPI]
public sealed record ScimCsvSourceRows(
    ImmutableArray<ScimSourceRow> Rows,
    ImmutableArray<ScimUnreadRecord> Unread
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimCsvSourceRows);
}
