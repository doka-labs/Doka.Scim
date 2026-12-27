namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     The read grants, write grants and write ranks that the channel configuration of one tenant declares for its
///     channels.
/// </summary>
/// <remarks>
///     A field is an attribute path in the form of the channel configuration: <c>userName</c>, <c>name.givenName</c>,
///     or <c>emails[type eq "work"]</c> for the elements of one type value of a multi-valued attribute. The bare name
///     of a multi-valued attribute stands for its elements without a type, or for all its elements when it has no
/// <c>type</c> sub-attribute.
/// </remarks>
internal interface IScimChannelFields
{
    /// <summary>Gets the identifiers of all configured channels of the tenant.</summary>
    IReadOnlyCollection<string> Channels { get; }

    /// <summary>Reports whether a channel may read a field of a resource type.</summary>
    bool CanRead(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string field
    );

    /// <summary>Reports whether a channel may read any part of a top-level attribute of a resource type.</summary>
    bool CanReadAny(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string attribute
    );

    /// <summary>Reports whether a channel may write a field of a resource type.</summary>
    bool CanWrite(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string field
    );

    /// <summary>
    ///     Gets the type values whose elements of a multi-valued attribute with a <c>type</c> sub-attribute a channel
    ///     may read, or write when <paramref name="write" /> is set, or null when it may access every element.
    /// </summary>
    /// <remarks>
    ///     An element without a type is covered only by null. The set holds the spellings of the configuration and
    ///     finds a type value in every spelling that <see cref="ScimTypeValueComparer" /> takes for the same.
    /// </remarks>
    IReadOnlySet<string>? ElementTypes(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string attribute,
        bool write
    );

    /// <summary>
    ///     Gets the configured rank of a channel for a field, or null when no write grant of the channel for the field
    ///     carries a rank, which the start allows only for a field with one writing channel.
    /// </summary>
    int? Rank(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string field
    );
}
