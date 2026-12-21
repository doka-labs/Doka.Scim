namespace Doka.EntityFrameworkCore.Scim;

/// <summary>One returned row of a search page with the fields its branch may return and its sort position.</summary>
internal sealed class ScimSearchPageRow
{
    public string Branch { get; init; } = string.Empty;
    public string Id { get; init; } = string.Empty;
    public string ResourceType { get; init; } = string.Empty;
    public string? UserName { get; init; }
    public bool? Active { get; init; }
    public string? Display { get; init; }
    public string? External { get; init; }
    public long Created { get; init; }
    public long Modified { get; init; }
    public long Revision { get; init; }
    public string? Sort { get; init; }
    public long Bucket { get; init; }
    public bool Missing { get; init; }
    public string IdSort { get; init; } = string.Empty;
}
