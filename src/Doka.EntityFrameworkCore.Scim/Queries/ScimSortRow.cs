namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimSortRow
{
    public required ScimSearchRow Row { get; init; }
    public string? Sort { get; init; }
    public long Bucket { get; init; }
    public bool Missing { get; init; }
}
