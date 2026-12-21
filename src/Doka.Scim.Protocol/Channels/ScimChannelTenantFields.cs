namespace Doka.Scim.Protocol.Channels;

/// <summary>Serves the read grants, write grants and ranks of the configured channels of one tenant.</summary>
internal sealed class ScimChannelTenantFields : IScimChannelFields
{
    private const string TypeSelector = "[type eq ";

    private static readonly IReadOnlySet<string> s_none = new HashSet<string>();

    private readonly Dictionary<string, ScimChannelEntry> _channels;

    internal ScimChannelTenantFields(
        IEnumerable<ScimChannelEntry> channels
    )
    {
        _channels = channels.ToDictionary(entry => entry.Channel.Id, StringComparer.Ordinal);
    }

    public IReadOnlyCollection<string> Channels => _channels.Keys;

    public bool CanRead(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string field
    ) => Policy(channelId, resourceType) is { } policy
        && Has(policy, resourceType, schemaId, field, ScimChannelFieldAccess.Read);

    public bool CanReadAny(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string attribute
    ) => Policy(channelId, resourceType) is { } policy && policy.CanReadField(schemaId, attribute);

    public bool CanWrite(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string field
    ) => Policy(channelId, resourceType) is { } policy
        && Has(policy, resourceType, schemaId, field, ScimChannelFieldAccess.Write);

    public IReadOnlySet<string>? ElementTypes(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string attribute,
        bool write
    ) => Policy(channelId, resourceType) is { } policy
        ? policy.ElementTypes(
            schemaId,
            attribute,
            write
                ? ScimChannelFieldAccess.Write
                : ScimChannelFieldAccess.Read)
        : s_none;

    public int? Rank(
        string channelId,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string field
    )
    {
        if (Policy(channelId, resourceType) is not { } policy)
        {
            return null;
        }

        var (path, typeValue, _) = Parse(resourceType, schemaId, field);

        return policy.Rank(schemaId, path, typeValue);
    }

    private static bool Has(
        ScimChannelResourcePolicy policy,
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string field,
        ScimChannelFieldAccess access
    )
    {
        var (path, typeValue, element) = Parse(resourceType, schemaId, field);
        if (element)
        {
            return access == ScimChannelFieldAccess.Read
                ? policy.CanReadElement(schemaId, path, typeValue)
                : policy.CanWriteElement(schemaId, path, typeValue);
        }

        return access == ScimChannelFieldAccess.Read
            ? policy.CanReadField(schemaId, path)
            : policy.CanWriteField(schemaId, path);
    }

    private ScimChannelResourcePolicy? Policy(
        string channelId,
        ScimResourceTypeDefinition resourceType
    ) => _channels.TryGetValue(channelId, out var entry)
        ? entry.Policy.For(resourceType)
        : null;

    /// <summary>
    ///     Splits a field into its attribute path and type value, and tells whether it names elements of a
    ///     multi-valued attribute with a <c>type</c> sub-attribute.
    /// </summary>
    private static (string Path, string? TypeValue, bool Element) Parse(
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string field
    )
    {
        var selector = field.IndexOf(TypeSelector, StringComparison.Ordinal);
        if (selector > 0
            && field.EndsWith(']')
            && JsonSerializer.Deserialize<string>(field[(selector + TypeSelector.Length)..^1]) is { } typeValue)
        {
            return (field[..selector], typeValue, true);
        }

        var typed = !field.Contains('.', StringComparison.Ordinal)
            && Attribute(resourceType, schemaId, field) is { MultiValued: true } attribute
            && attribute.TryGetSubAttribute(ScimAttributeNames.Type, out _);

        return (field, null, typed);
    }

    private static ScimAttributeDefinition? Attribute(
        ScimResourceTypeDefinition resourceType,
        string schemaId,
        string name
    )
    {
        var schema = string.Equals(resourceType.BaseSchema.Id, schemaId, StringComparison.OrdinalIgnoreCase)
            ? resourceType.BaseSchema
            : resourceType
                .Extensions
                .Select(extension => extension.Schema)
                .FirstOrDefault(extension => string.Equals(extension.Id, schemaId, StringComparison.OrdinalIgnoreCase));

        return schema is not null && schema.TryGetAttribute(name, out var attribute)
            ? attribute
            : null;
    }
}
