namespace Doka.EntityFrameworkCore.Scim;

/// <summary>One declared schema or one assigned element of a scoped resource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[PrimaryKey(nameof(StorageKey), nameof(NodeNumber))]
public sealed partial class ScimAttributeRecord
{
    /// <summary>Gets the foreign key to the source-scoped resource.</summary>
    public required string StorageKey { get; init; }

    /// <summary>Gets this node's identity within the resource snapshot.</summary>
    public required int NodeNumber { get; init; }

    /// <summary>Gets the owning node within the same resource.</summary>
    public int? ParentNumber { get; init; }

    /// <summary>Gets this element's position in a multi-valued field.</summary>
    public int Position { get; init; }

    /// <summary>Gets the owning schema's canonical identifier.</summary>
    public required string SchemaId { get; init; }

    /// <summary>Gets the canonical local attribute path. A schema node has an empty path.</summary>
    public required string AttributePath { get; init; }

    /// <summary>Gets the indexed digest of resource type, schema URI and path.</summary>
    public required string FieldKey { get; init; }

    /// <summary>Gets the registered SCIM type, or null for a declared schema container.</summary>
    public ScimAttributeType? DataType { get; init; }

    /// <summary>Gets the text stored directly in the relational text column.</summary>
    public string? TextValue { get; internal set; }

    /// <summary>Gets the value of a Boolean attribute, or null for every other type.</summary>
    public bool? BooleanValue { get; internal set; }

    /// <summary>Gets the original validated reference URI.</summary>
    public string? ReferenceValue { get; internal set; }

    /// <summary>Gets the target storage key for an Enterprise manager ID or local reference, or a marker for a nonlocal
    /// reference. The ID of an endpoint application that a Device names has its target storage key here too.</summary>
    public string? ManagerTargetKey { get; internal set; }

    /// <summary>Gets binary octets or the UTF-8 payload of a text value containing U+0000.</summary>
    public byte[]? BinaryValue { get; internal set; }

    /// <summary>Gets the original JSON numeric lexeme for lossless wire output.</summary>
    public string? NumberLexeme { get; internal set; }

    /// <summary>Gets the exact mathematical value's unsigned lexicographic order key.</summary>
    public byte[]? NumberOrder { get; internal set; }

    /// <summary>Gets the original XML Schema dateTime spelling, including optional timezone.</summary>
    public string? DateTimeLexeme { get; internal set; }

    /// <summary>Gets the ordered UTC or local calendar coordinates, as indicated by HasTimeZone.</summary>
    public byte[]? DateTimeOrder { get; internal set; }

    /// <summary>Gets whether the submitted dateTime specified a timezone.</summary>
    public bool? HasTimeZone { get; internal set; }

    internal void StoreText(
        string text
    )
    {
        // WHY: PostgreSQL text columns exclude U+0000. The type discriminator distinguishes UTF-8 text from SCIM
        // binary.
        if (text.Contains('\0'))
        {
            BinaryValue = Encoding.UTF8.GetBytes(text);
        }
        else
        {
            TextValue = text;
        }
    }

    internal string ReadText() => TextValue
        ?? (BinaryValue is { } bytes
            ? Encoding.UTF8.GetString(bytes)
            : throw new InvalidOperationException("The assigned text value is missing."));

    internal string ReadReference() => ReferenceValue
        ?? throw new InvalidOperationException("The assigned reference value is missing.");

    internal string? GetManagerTargetKey(
        string tenant,
        string source,
        ScimReferenceComparison references
    )
    {
        if (SchemaId != ScimIdentitySchemas.EnterpriseUser.Id
            || AttributePath != ScimAttributePaths.ManagerRef
            || ReferenceValue is null)
        {
            return null;
        }

        var id = references.GetLocalResourceId(ReferenceValue, ScimResourceTypeNames.User);

        return id is null
            ? "-"
            : ScimIdentityReservation.KeyFor(tenant, source, id);
    }
}
