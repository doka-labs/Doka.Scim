namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     The channel that wrote the current value of one field of a resource, with its rank for that write.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimFieldOriginRecord
{
    /// <summary>Gets the principal resource key in the authoritative source inventory.</summary>
    public string StorageKey { get; internal set; } = "";

    /// <summary>Gets the digest of the schema and the field.</summary>
    public string FieldKey { get; internal set; } = "";

    /// <summary>Gets the schema URI of the field.</summary>
    public string SchemaId { get; internal set; } = "";

    /// <summary>Gets the field in the form of the channel configuration, such as <c>name.givenName</c>.</summary>
    public string Field { get; internal set; } = "";

    /// <summary>Gets the channel that wrote the current value.</summary>
    public string ChannelId { get; internal set; } = "";

    /// <summary>Gets the rank of the channel for the field at the time of the write, or null without a rank.</summary>
    public int? Rank { get; internal set; }
}
