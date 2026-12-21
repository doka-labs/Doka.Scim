namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimMemberRewrite
{
    /// <summary>Maps the agreed members of a filter to their targets.</summary>
    /// <exception cref="ScimProtocolException">
    ///     An element predicate mixes the member with other sub-attributes.
    /// </exception>
    internal static ScimFilter Filter(
        ScimMemberAgreement agreement,
        ScimFilter filter,
        out int mapped
    )
    {
        var count = 0;
        var result = Map(filter);
        mapped = count;

        return result;

        ScimFilter Map(
            ScimFilter node
        )
        {
            switch (node)
            {
                case ScimAttributeFilter atom when RuleFor(agreement, atom.Path) is { } rule:
                    count++;

                    return rule.Element is { } element
                        ? new ScimValuePathFilter(
                            rule.TargetPath,
                            Conjunction(rule, new ScimAttributeFilter(Value(element), atom.Operation, atom.Literal)))
                        : new ScimAttributeFilter(rule.TargetPath, atom.Operation, atom.Literal);
                case ScimValuePathFilter list when ParentRule(agreement, list.Path, list.Predicate) is { } rule:
                    count++;

                    return MapElementPredicate(rule, list);
                case ScimLogicalFilter { IsConjunction: true } logical when Shared(logical) is { } shared:
                    return Merge(logical, shared);
                case ScimLogicalFilter logical:
                    return new ScimLogicalFilter(Map(logical.Left), Map(logical.Right), logical.IsConjunction);
                case ScimNegatedFilter negated:
                    return new ScimNegatedFilter(Map(negated.Operand));
                default:
                    return node;
            }
        }

        // WHY: Members of one agreed element describe that single element, so comparisons joined by "and" must
        // hold for the same element; separate element filters could each match a different one.
        Dictionary<string, List<(ScimAttributeFilter Atom, ScimMemberElement Element)>>? Shared(
            ScimLogicalFilter logical
        )
        {
            var shared = Operands(logical)
                .Select(operand => operand is ScimAttributeFilter atom
                    && RuleFor(agreement, atom.Path) is { Element: { } element } rule
                        ? (Selector: rule.ElementSelector, Atom: atom, Element: element)
                        : default)
                .Where(item => item.Selector is not null)
                .GroupBy(item => item.Selector, StringComparer.Ordinal)
                .Where(group => group
                    .Skip(1)
                    .Any())
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .Select(item => (item.Atom, item.Element))
                        .ToList(),
                    StringComparer.Ordinal);

            return shared.Count == 0
                ? null
                : shared;
        }

        ScimFilter Merge(
            ScimLogicalFilter logical,
            Dictionary<string, List<(ScimAttributeFilter Atom, ScimMemberElement Element)>> shared
        )
        {
            List<ScimFilter> parts = [];
            HashSet<string> merged = [];
            foreach (var operand in Operands(logical))
            {
                ScimFilter next;
                if (operand is ScimAttributeFilter atom
                    && RuleFor(agreement, atom.Path) is { Element: not null } rule
                    && shared.TryGetValue(rule.ElementSelector, out var members))
                {
                    if (!merged.Add(rule.ElementSelector))
                    {
                        continue;
                    }

                    count += members.Count;
                    var predicate = members
                        .Select(member => (ScimFilter)new ScimAttributeFilter(
                            Value(member.Element),
                            member.Atom.Operation,
                            member.Atom.Literal))
                        .Aggregate((left, right) => new ScimLogicalFilter(left, right, true));

                    next = new ScimValuePathFilter(rule.TargetPath, Conjunction(rule, predicate));
                }
                else
                {
                    next = Map(operand);
                }

                parts.Add(next);
            }

            return parts.Aggregate((left, right) => new ScimLogicalFilter(left, right, true));
        }
    }

    /// <summary>Lists the operands of a chain of conjunctions from left to right.</summary>
    private static IEnumerable<ScimFilter> Operands(
        ScimFilter node
    ) => node is ScimLogicalFilter { IsConjunction: true } logical
        ? Operands(logical.Left)
            .Concat(Operands(logical.Right))
        : [node];

    /// <summary>Maps one attribute list entry or sort path; returns the input when it names no agreed member.</summary>
    /// <exception cref="ScimProtocolException">
    ///     The entry names an element target where only a whole element fits.
    /// </exception>
    internal static string Attribute(
        ScimMemberAgreement agreement,
        string path,
        ScimMemberPathUse use,
        out bool mapped
    )
    {
        mapped = false;
        if (!ScimFilterParser.TryParsePath(path, out var parsed)
            || RuleFor(agreement, parsed) is not { } rule)
        {
            return path;
        }

        mapped = true;

        // WHY: An element target is included through its whole attribute; only a whole attribute can be removed or
        // sorted by, so excluding or sorting by one element cannot be expressed.
        return rule.Element is null || use == ScimMemberPathUse.Include
            ? rule.TargetText
            : throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                $"The agreed member {rule.Key} selects an element and cannot be excluded or sorted by.");
    }

    private static ScimMemberRule? RuleFor(
        ScimMemberAgreement agreement,
        ScimFilterPath path
    ) => agreement.Rules.FirstOrDefault(rule => rule.Names(path));

    /// <summary>Finds the rule whose member an element predicate of its parent names.</summary>
    private static ScimMemberRule? ParentRule(
        ScimMemberAgreement agreement,
        ScimFilterPath path,
        ScimFilter predicate
    ) => agreement.Rules.FirstOrDefault(rule => rule.Parent is not null
        && path.SubAttribute is null
        && rule.InSchema(path.Schema)
        && string.Equals(path.Attribute, rule.Parent.Name, StringComparison.OrdinalIgnoreCase)
        && Atoms(predicate)
            .Any(atom => string.Equals(atom.Path.Attribute, rule.Member, StringComparison.OrdinalIgnoreCase)));

    private static ScimFilter MapElementPredicate(
        ScimMemberRule rule,
        ScimValuePathFilter list
    )
    {
        if (Atoms(list.Predicate)
            .Any(atom => !string.Equals(atom.Path.Attribute, rule.Member, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                $"A filter cannot combine the agreed member {rule.Key} with other sub-attributes of its element.");
        }

        return rule.Element is { } element
            ? new ScimValuePathFilter(rule.TargetPath, Conjunction(rule, Retarget(list.Predicate, Value(element))))
            : Retarget(list.Predicate, rule.TargetPath);
    }

    private static ScimFilter Retarget(
        ScimFilter node,
        ScimFilterPath target
    ) => node switch
    {
        ScimAttributeFilter atom => new ScimAttributeFilter(target, atom.Operation, atom.Literal),
        ScimLogicalFilter logical => new ScimLogicalFilter(
            Retarget(logical.Left, target),
            Retarget(logical.Right, target),
            logical.IsConjunction),
        ScimNegatedFilter negated => new ScimNegatedFilter(Retarget(negated.Operand, target)),
        _ => throw new ScimProtocolException(
            ScimHttpStatusCodes.BadRequest,
            ScimErrorKeywords.InvalidFilter,
            "The search filter is invalid."),
    };

    private static ScimFilter Conjunction(
        ScimMemberRule rule,
        ScimFilter value
    )
    {
        var result = value;
        foreach (var (key, fixedValue) in rule.Target.FixedValues.OrderByDescending(
            item => item.Key,
            StringComparer.Ordinal))
        {
            result = new ScimLogicalFilter(
                new ScimAttributeFilter(
                    new ScimFilterPath(null, key, null),
                    ScimFilterOperator.Equal,
                    JsonSerializer.SerializeToElement(fixedValue)),
                result,
                true);
        }

        return result;
    }

    private static ScimFilterPath Value(
        ScimMemberElement element
    ) => new(null, element.Value, null);

    private static IEnumerable<ScimAttributeFilter> Atoms(
        ScimFilter node
    ) => node switch
    {
        ScimAttributeFilter atom => [atom],
        ScimLogicalFilter logical => Atoms(logical.Left)
            .Concat(Atoms(logical.Right)),
        ScimNegatedFilter negated => Atoms(negated.Operand),
        _ => [],
    };
}
