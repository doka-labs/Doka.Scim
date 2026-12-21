namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimManagerDisplayRow
{
    public required string OwnerKey { get; init; }
    public string? DisplayMatch { get; init; }
    public string? DisplaySort { get; init; }
    public string? DisplayJsonSuffix { get; init; }
    public long DisplayBucket { get; init; }
}
