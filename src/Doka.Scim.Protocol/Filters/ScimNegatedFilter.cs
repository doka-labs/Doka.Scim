namespace Doka.Scim.Protocol.Filters;

/// <summary>Negates the complete enclosed predicate.</summary>
[PublicAPI]
public sealed class ScimNegatedFilter : ScimFilter
{
    internal ScimNegatedFilter(
        ScimFilter operand
    )
    {
        Operand = operand;
    }

    /// <summary>Gets the enclosed predicate.</summary>
    public ScimFilter Operand { get; }
}
