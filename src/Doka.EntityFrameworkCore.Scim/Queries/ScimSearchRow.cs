namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimSearchRow
{
    public string Branch { get; init; } = string.Empty;
    public required ScimResourceRecord Resource { get; init; }
    public string? WireVersion { get; init; }

    // WHY: The version, its token and the modification time are those of the requesting channel, or of the
    // resource when the search names no channel.
    public long Revision { get; init; }
    public long ModifiedUtcTicks { get; init; }
    public string VersionToken { get; init; } = string.Empty;
    public bool UsesTypedSort { get; init; }
    public string? TypedSort { get; init; }
    public long TypedBucket { get; init; }
    public string? UserName { get; init; }
    public bool? Active { get; init; }
    public string? UserNameMatch { get; init; }
    public string? UserNameSort { get; init; }
    public long? UserNameBucket { get; init; }
}
