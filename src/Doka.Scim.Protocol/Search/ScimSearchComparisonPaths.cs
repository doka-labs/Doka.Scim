namespace Doka.Scim.Protocol.Search;

internal static class ScimSearchComparisonPaths
{
    internal static IEnumerable<(ScimAttributeFilter Atom, ScimFilterPath Path)> Enumerate(
        ScimFilter filter
    )
    {
        var pending = new Stack<(ScimFilter Node, ScimFilterPath? Parent)>();
        pending.Push((filter, null));
        while (pending.TryPop(out var entry))
        {
            switch (entry.Node)
            {
                case ScimLogicalFilter logical:
                    pending.Push((logical.Right, entry.Parent));
                    pending.Push((logical.Left, entry.Parent));
                    break;
                case ScimNegatedFilter negated:
                    pending.Push((negated.Operand, entry.Parent));
                    break;
                case ScimValuePathFilter selector:
                    pending.Push((selector.Predicate, selector.Path));
                    break;
                case ScimAttributeFilter atom when atom.Operation != ScimFilterOperator.Present
                    && atom.Literal.ValueKind != JsonValueKind.Null:
                    yield return (atom, entry.Parent is null
                        ? atom.Path
                        : new ScimFilterPath(
                            atom.Path.Schema ?? entry.Parent.Schema,
                            entry.Parent.Attribute,
                            atom.Path.Attribute));

                    break;
            }
        }
    }
}
