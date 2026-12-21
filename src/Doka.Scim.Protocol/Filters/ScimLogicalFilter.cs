namespace Doka.Scim.Protocol.Filters;

/// <summary>A conjunction or disjunction of complete predicates.</summary>
[PublicAPI]
public sealed class ScimLogicalFilter : ScimFilter
{
    internal ScimLogicalFilter(
        ScimFilter left,
        ScimFilter right,
        bool isConjunction
    )
    {
        Left = left;
        Right = right;
        IsConjunction = isConjunction;
    }

    /// <summary>Gets the first predicate.</summary>
    public ScimFilter Left { get; }

    /// <summary>Gets the second predicate.</summary>
    public ScimFilter Right { get; }

    /// <summary>Gets whether both predicates must match; otherwise either may match.</summary>
    public bool IsConjunction { get; }
}
