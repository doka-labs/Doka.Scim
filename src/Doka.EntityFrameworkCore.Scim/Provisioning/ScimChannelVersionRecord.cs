namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     The version and the modification time that one channel receives for a resource, recorded at the last change
///     the channel can read.
/// </summary>
/// <remarks>A channel without a row receives the channel base values of the resource.</remarks>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimChannelVersionRecord
{
    /// <summary>Gets the principal resource key in the authoritative source inventory.</summary>
    public string StorageKey { get; internal set; } = "";

    /// <summary>Gets the configured channel.</summary>
    public string ChannelId { get; internal set; } = "";

    /// <summary>Gets the resource revision of the last change the channel can read.</summary>
    public long Revision { get; internal set; }

    /// <summary>Gets the UTC ticks of the last change the channel can read.</summary>
    public long ModifiedUtcTicks { get; internal set; }

    /// <summary>Gets the indexed lowercase revision token of the channel's validator.</summary>
    public string VersionToken { get; internal set; } = "";
}
