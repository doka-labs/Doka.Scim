namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     The defined attribute that receives the value of a member a qualified client sends outside any schema.
/// </summary>
[PublicAPI]
public sealed class ScimMemberTarget
{
    private ScimMemberTarget(
        string attribute,
        ImmutableDictionary<string, string> fixedValues,
        string? valueAttribute
    )
    {
        Attribute = attribute;
        FixedValues = fixedValues;
        ValueAttribute = valueAttribute;
    }

    /// <summary>
    ///     Gets the attribute path: the receiving attribute of <see cref="AttributePath(string)" /> or the multi-valued
    ///     attribute of <see cref="Element" />.
    /// </summary>
    public string Attribute { get; }

    /// <summary>Gets the sub-attribute values that identify the element of <see cref="Element" />.</summary>
    public ImmutableDictionary<string, string> FixedValues { get; }

    /// <summary>Gets the sub-attribute of the element of <see cref="Element" /> that receives the value.</summary>
    public string? ValueAttribute { get; }

    /// <summary>Gets whether the value becomes an element of a multi-valued attribute.</summary>
    public bool IsElement => ValueAttribute is not null;

    /// <summary>Moves the value to an attribute path, such as an attribute of an extension schema.</summary>
    /// <param name="path">The attribute path in SCIM attribute notation, qualified by its schema URN if needed.</param>
    public static ScimMemberTarget AttributePath(
        string path
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return new ScimMemberTarget(path, ImmutableDictionary<string, string>.Empty, null);
    }

    /// <summary>
    ///     Makes the value a sub-attribute of one element of a multi-valued attribute that the fixed sub-attribute
    ///     values identify, such as the <c>value</c> of an <c>emails</c> element of type <c>external</c>.
    /// </summary>
    /// <param name="attribute">
    ///     The multi-valued complex attribute, qualified by its schema URN when an extension defines it.
    /// </param>
    /// <param name="fixedValues">
    ///     The string sub-attribute values that identify the element; not the receiving sub-attribute.
    /// </param>
    /// <param name="valueAttribute">The sub-attribute that receives the value, <c>value</c> by default.</param>
    public static ScimMemberTarget Element(
        string attribute,
        IReadOnlyDictionary<string, string> fixedValues,
        string valueAttribute = ScimAttributeNames.Value
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attribute);
        ArgumentNullException.ThrowIfNull(fixedValues);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueAttribute);
        if (fixedValues.Count == 0)
        {
            throw new ArgumentException("An element target needs at least one identifying value.", nameof(fixedValues));
        }

        return new ScimMemberTarget(
            attribute,
            fixedValues.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase),
            valueAttribute);
    }
}
