namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimMembershipSearchRow
{
    public required string OwnerKey { get; init; }
    public required string TargetKey { get; init; }
    public int Position { get; init; }
    public string? ValueMatch { get; init; }
    public string? ValueSort { get; init; }
    public string? DisplayMatch { get; init; }
    public string? DisplaySort { get; init; }
    public string? TypeMatch { get; init; }
    public string? TypeSort { get; init; }
    public string? ReferenceMatch { get; init; }
    public string? ReferenceFragment { get; init; }
    public string? ReferenceSort { get; init; }
    public long ValueSortBucket { get; init; }
    public long TypeSortBucket { get; init; }
    public long DisplaySortBucket { get; init; }
    public long ReferenceSortBucket { get; init; }
}
