namespace Doka.Scim.Protocol.Filters;

/// <summary>Tests the presence or value of an attribute.</summary>
[PublicAPI]
public sealed class ScimAttributeFilter : ScimFilter
{
    internal ScimAttributeFilter(
        ScimFilterPath path,
        ScimFilterOperator operation,
        JsonElement literal
    )
    {
        Path = path;
        Operation = operation;
        Literal = literal;
    }

    /// <summary>Gets the target attribute path.</summary>
    public ScimFilterPath Path { get; }

    /// <summary>Gets how the attribute value is compared with the literal.</summary>
    public ScimFilterOperator Operation { get; }

    /// <summary>Gets the exact JSON scalar. Its kind is Undefined for presence tests.</summary>
    public JsonElement Literal { get; }

    internal ScimAttributeDefinition? ImplicitValue(
        ScimAttributeDefinition field
    ) => Operation != ScimFilterOperator.Present
        && field is { Type: ScimAttributeType.Complex, MultiValued: true }
        && field.TryGetSubAttribute(ScimAttributeNames.Value, out var value)
            ? value
            : null;
}
