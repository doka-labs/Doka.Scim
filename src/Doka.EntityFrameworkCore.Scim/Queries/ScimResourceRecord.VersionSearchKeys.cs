namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimResourceRecord
{
    /// <summary>Exact ASCII JSON tail of the manager-dependent representation validator for a named User.</summary>
    public string? ManagerDisplayJsonSuffix { get; internal set; }

    /// <summary>Indexed lowercase resource revision token for exact validator lookups.</summary>
    public string VersionToken { get; internal set; } = string.Empty;

    /// <summary>Scalar match key of the revision-dependent validator suffix.</summary>
    public string VersionSuffixMatch { get; internal set; } = string.Empty;

    /// <summary>Primary collation weights of the validator suffix.</summary>
    public string VersionSuffixPrimary { get; internal set; } = string.Empty;

    /// <summary>Secondary collation weights of the validator suffix.</summary>
    public string VersionSuffixSecondary { get; internal set; } = string.Empty;

    /// <summary>Tertiary collation weights of the validator suffix.</summary>
    public string VersionSuffixTertiary { get; internal set; } = string.Empty;

    /// <summary>Scalar tie breaker of the ASCII validator suffix.</summary>
    public string VersionSuffixScalars { get; internal set; } = string.Empty;

    /// <summary>
    ///     Gets the revision that a channel without a version row receives: the creation revision, or the revision of
    ///     the last write that named no channel.
    /// </summary>
    public long ChannelBaseRevision { get; internal set; } = 1;

    /// <summary>Gets the UTC ticks that a channel without a version row receives as its modification time.</summary>
    public long ChannelBaseModifiedUtcTicks { get; internal set; }

    /// <summary>Gets the indexed lowercase revision token of <see cref="ChannelBaseRevision" />.</summary>
    public string ChannelBaseVersionToken { get; internal set; } = string.Empty;

    internal void PrepareManagerDisplayJsonSuffix()
    {
        ManagerDisplayJsonSuffix = ResourceType == ScimResourceTypeNames.User
            && BaseSchemaId == ScimIdentitySchemas.User.Id
            && !string.IsNullOrEmpty(DisplayName)
                ? ScimResourceVersion.ManagerDisplayJsonSuffix(DisplayName)
                : null;
    }

    internal void PrepareVersionKeys()
    {
        var scope = new ScimProvisioningScope(TenantId, SourceId, "store");
        VersionToken = ScimResourceVersion.Token(scope, ResourceType, Id, Revision);
        ChannelBaseVersionToken = ScimResourceVersion.Token(scope, ResourceType, Id, ChannelBaseRevision);
        var suffix = VersionToken + "\"";
        VersionSuffixMatch = ScimIdentitySearchKeys.Match(suffix);
        var parts = ScimUriSortParts.FromText(suffix);
        VersionSuffixPrimary = parts.Primary;
        VersionSuffixSecondary = parts.Secondary;
        VersionSuffixTertiary = parts.Tertiary;
        VersionSuffixScalars = parts.Original;
    }
}
