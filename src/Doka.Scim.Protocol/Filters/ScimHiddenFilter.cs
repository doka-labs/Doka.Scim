namespace Doka.Scim.Protocol.Filters;

/// <summary>Replaces each comparison of a hidden attribute in a filter with a predicate that is never true.</summary>
/// <remarks>
///     WHY: A hidden field does not exist for the caller. A refusal with 403 would reveal that it exists, so the
///     comparison evaluates false like one of an undefined attribute; an enclosing <c>not</c> still negates it.
/// </remarks>
internal static class ScimHiddenFilter
{
    // WHY: Every resource carries an id, so "not (id pr)" is false for each of them and every store already
    // evaluates it; a dedicated constant node would need its own translation in each store.
    private static readonly ScimFilter s_never = new ScimNegatedFilter(
        new ScimAttributeFilter(
            new ScimFilterPath(null, ScimAttributeNames.Id, null),
            ScimFilterOperator.Present,
            default));

    internal static ScimFilter Rewrite(
        ScimFilter filter,
        Func<ScimFilterPath, bool> isHidden
    ) => filter switch
    {
        ScimAttributeFilter attribute => isHidden(attribute.Path)
            ? s_never
            : attribute,
        ScimValuePathFilter element => isHidden(element.Path)
            ? s_never
            : Element(element, isHidden),
        ScimLogicalFilter logical => Logical(logical, isHidden),
        ScimNegatedFilter negated => Rewrite(negated.Operand, isHidden) is var operand
            && ReferenceEquals(operand, negated.Operand)
                ? negated
                : new ScimNegatedFilter(operand),
        _ => filter,
    };

    private static ScimLogicalFilter Logical(
        ScimLogicalFilter logical,
        Func<ScimFilterPath, bool> isHidden
    )
    {
        var left = Rewrite(logical.Left, isHidden);
        var right = Rewrite(logical.Right, isHidden);

        return ReferenceEquals(left, logical.Left) && ReferenceEquals(right, logical.Right)
            ? logical
            : new ScimLogicalFilter(left, right, logical.IsConjunction);
    }

    // WHY: Inside the brackets a path names a sub-attribute of the element, where the never-true predicate cannot be
    // written. An element predicate that compares a hidden sub-attribute therefore makes the whole element test
    // never true, which is stricter than an undefined leaf only when it is combined with another sub-attribute by or.
    private static ScimFilter Element(
        ScimValuePathFilter element,
        Func<ScimFilterPath, bool> isHidden
    ) => Mentions(
        element.Predicate,
        path => path.Schema is null
            && path.SubAttribute is null
            && isHidden(element.Path with { SubAttribute = path.Attribute }))
        ? s_never
        : element;

    private static bool Mentions(
        ScimFilter filter,
        Func<ScimFilterPath, bool> isHidden
    ) => filter switch
    {
        ScimAttributeFilter attribute => isHidden(attribute.Path),
        ScimLogicalFilter logical => Mentions(logical.Left, isHidden) || Mentions(logical.Right, isHidden),
        ScimNegatedFilter negated => Mentions(negated.Operand, isHidden),
        _ => false,
    };
}
