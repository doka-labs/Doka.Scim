namespace Doka.Scim.Protocol.Filters;

/// <summary>Rewrites comparisons of a list's primary flag so that an element without the flag reads as false.</summary>
/// <remarks>
///     WHY: RFC 7643 section 2.4 assumes primary false where it is not specified. A comparison with false only sees
///     assigned values, so "primary eq false" and "primary ne true" become "not (primary eq true)" within the element,
///     and "primary ne false" becomes "primary eq true". Every store then evaluates the same assigned-value tests.
///     https://www.rfc-editor.org/rfc/rfc7643#section-2.4
/// </remarks>
internal static class ScimPrimaryFilter
{
    private static readonly JsonElement s_true = JsonSerializer.SerializeToElement(true);

    /// <summary>Rewrites a resource filter of the given type.</summary>
    internal static ScimFilter Rewrite(
        ScimFilter filter,
        ScimResourceTypeDefinition type
    ) => Map(
        filter,
        node => node switch
        {
            ScimAttributeFilter attribute when List(attribute.Path, type) is { } list
                && attribute.Path.SubAttribute is { } name
                && IsPrimary(list, name) => Element(attribute, name),
            ScimValuePathFilter element when List(element.Path, type) is { } list => Selector(element, list),
            _ => node,
        });

    /// <summary>Rewrites the predicate of an element selector over the given list.</summary>
    internal static ScimFilter RewriteSelector(
        ScimFilter predicate,
        ScimAttributeDefinition list
    ) => Map(
        predicate,
        node => node is ScimAttributeFilter { Path: { Schema: null, SubAttribute: null } } attribute
            && IsPrimary(list, attribute.Path.Attribute)
                ? Flag(attribute) ?? attribute
                : node);

    // WHY: Filters may nest thousands of logical nodes, so the tree is rebuilt with an explicit stack instead of
    // recursion; unchanged subtrees keep their identity.
    private static ScimFilter Map(
        ScimFilter root,
        Func<ScimFilter, ScimFilter> leaf
    )
    {
        var work = new Stack<(ScimFilter Node, bool Exit)>();
        var results = new Stack<ScimFilter>();
        work.Push((root, false));
        while (work.TryPop(out var entry))
        {
            switch (entry.Node)
            {
                case ScimLogicalFilter logical when !entry.Exit:
                    work.Push((logical, true));
                    work.Push((logical.Right, false));
                    work.Push((logical.Left, false));
                    break;
                case ScimLogicalFilter logical:
                    var right = results.Pop();
                    var left = results.Pop();
                    results.Push(
                        ReferenceEquals(left, logical.Left) && ReferenceEquals(right, logical.Right)
                            ? logical
                            : new ScimLogicalFilter(left, right, logical.IsConjunction));

                    break;
                case ScimNegatedFilter negated when !entry.Exit:
                    work.Push((negated, true));
                    work.Push((negated.Operand, false));
                    break;
                case ScimNegatedFilter negated:
                    var operand = results.Pop();
                    results.Push(
                        ReferenceEquals(operand, negated.Operand)
                            ? negated
                            : new ScimNegatedFilter(operand));

                    break;
                default:
                    results.Push(leaf(entry.Node));
                    break;
            }
        }

        return results.Pop();
    }

    private static ScimAttributeDefinition? List(
        ScimFilterPath path,
        ScimResourceTypeDefinition type
    ) => path.ResolveSchema(type) is { } schema
        && schema.TryGetAttribute(path.Attribute, out var attribute)
        && attribute is { Type: ScimAttributeType.Complex, MultiValued: true }
            ? attribute
            : null;

    private static bool IsPrimary(
        ScimAttributeDefinition list,
        string name
    ) => name.Equals(ScimAttributeNames.Primary, StringComparison.OrdinalIgnoreCase)
        && list.TryGetSubAttribute(name, out var primary)
        && primary is { Type: ScimAttributeType.Boolean, MultiValued: false };

    private static ScimFilter Element(
        ScimAttributeFilter attribute,
        string name
    ) => Flag(new ScimAttributeFilter(new ScimFilterPath(null, name, null), attribute.Operation, attribute.Literal)) is
        { } rewritten
        ? new ScimValuePathFilter(attribute.Path with { SubAttribute = null }, rewritten)
        : attribute;

    private static ScimValuePathFilter Selector(
        ScimValuePathFilter element,
        ScimAttributeDefinition list
    ) => RewriteSelector(element.Predicate, list) is var predicate && ReferenceEquals(predicate, element.Predicate)
        ? element
        : new ScimValuePathFilter(element.Path, predicate);

    // WHY: Only a boolean literal changes meaning; null, presence and other operators keep the assigned-value test.
    private static ScimFilter? Flag(
        ScimAttributeFilter attribute
    )
    {
        var literal = attribute.Literal.ValueKind;
        var assignedTrue = new ScimAttributeFilter(attribute.Path, ScimFilterOperator.Equal, s_true);

        return (attribute.Operation, literal) switch
        {
            (ScimFilterOperator.Equal, JsonValueKind.False) => new ScimNegatedFilter(assignedTrue),
            (ScimFilterOperator.NotEqual, JsonValueKind.True) => new ScimNegatedFilter(assignedTrue),
            (ScimFilterOperator.NotEqual, JsonValueKind.False) => assignedTrue,
            _ => null,
        };
    }
}
