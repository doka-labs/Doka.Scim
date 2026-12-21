namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The records of a CSV source file and the number of records that could not be read.</summary>
/// <param name="Rows">The readable records with their one-based record numbers.</param>
/// <param name="Unread">The number of records not read or not selectable, at least one for an incomplete parse.</param>
[PublicAPI]
public sealed record ScimCsvSourceRows(
    ImmutableArray<ScimSourceRow> Rows,
    int Unread
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimCsvSourceRows);
}
