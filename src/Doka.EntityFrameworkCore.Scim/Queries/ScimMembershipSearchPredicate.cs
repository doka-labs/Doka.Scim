namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimMembershipSearchPredicate
{
    private readonly string _collation;
    private readonly DbContext _context;
    private readonly ScimIdentitySearchRequest _request;
    private readonly ScimFilterEvaluator _validator;

    public ScimMembershipSearchPredicate(
        ScimIdentitySearchRequest request,
        DbContext context,
        string collation,
        ScimFilterEvaluator validator
    )
    {
        _request = request;
        _context = context;
        _collation = collation;
        _validator = validator;
    }

    /// <summary>
    ///     Builds the predicate of a membership filter. The result is null when the request may not read a named field.
    /// </summary>
    internal Expression? Bind(
        ScimFilter filter,
        ParameterExpression owner,
        bool multiple = false
    )
    {
        var field = ScimMembershipTarget.FieldForSchema(_request.ResourceType.BaseSchema.Id)
            ?? throw ScimSearchFields.Unsupported();

        var schema = _request.ResourceType.BaseSchema;
        if (!(_request.CanReadSchema?.Invoke(schema.Id) ?? true)
            || !_request.CanReadField(schema.Id, field))
        {
            return null;
        }

        schema.TryGetAttribute(field, out var property);
        var parent = property ?? throw ScimSearchFields.Unsupported();
        var attribute = filter as ScimAttributeFilter;
        var selector = filter as ScimValuePathFilter;
        if (selector is { Path.SubAttribute: not null })
        {
            throw ScimSearchFields.Unsupported();
        }

        var target = new MembershipField(schema, parent, field, selector, multiple);
        var predicate = selector?.Predicate ?? filter;
        if (CollectAtoms(predicate, target) is not { } atoms)
        {
            return null;
        }

        _ = _validator.Bind(filter, _request.ResourceType, multiple);
        var edge = Expression.Parameter(typeof(ScimMembershipSearchRow), "membership");
        var unassigned = attribute is { Operation: ScimFilterOperator.Equal, Literal.ValueKind: JsonValueKind.Null };
        var body = Compose(predicate, target, atoms, edge, unassigned);
        var query = ScimMembershipSearchQuery.Create(_context, _request);
        Expression<Func<ScimMembershipSearchRow, ScimSearchRow, bool>> owned = (member, row)
            => member.OwnerKey == row.Resource.StorageKey;

        var condition = Expression.AndAlso(Expression.Invoke(owned, edge, owner), body);
        var exists = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Any),
            [typeof(ScimMembershipSearchRow)],
            query.Expression,
            Expression.Lambda<Func<ScimMembershipSearchRow, bool>>(condition, edge));

        return unassigned
            ? Expression.Not(exists)
            : exists;
    }

    /// <summary>
    ///     Resolves the membership subattribute of every comparison in the filter. The result is null when the request
    ///     may not read one of them.
    /// </summary>
    private Dictionary<ScimAttributeFilter, ScimAttributeDefinition?>? CollectAtoms(
        ScimFilter predicate,
        MembershipField target
    )
    {
        Dictionary<ScimAttributeFilter, ScimAttributeDefinition?> atoms = [];
        var pending = new Stack<ScimFilter>();
        pending.Push(predicate);
        while (pending.TryPop(out var node))
        {
            if (target.SkipsUndefined(node))
            {
                continue;
            }

            switch (node)
            {
                case ScimLogicalFilter logic:
                    pending.Push(logic.Left);
                    pending.Push(logic.Right);
                    break;
                case ScimNegatedFilter negated: pending.Push(negated.Operand); break;
                case ScimAttributeFilter atom when TryResolve(atom, target, out var leaf): atoms[atom] = leaf; break;
                case ScimAttributeFilter: return null;
                default: throw ScimSearchFields.Unsupported();
            }
        }

        return atoms;
    }

    /// <summary>
    ///     Resolves the subattribute of one comparison and reports whether the request may read it. The presence of the
    ///     membership itself has no subattribute.
    /// </summary>
    private bool TryResolve(
        ScimAttributeFilter atom,
        MembershipField target,
        out ScimAttributeDefinition? leaf
    )
    {
        leaf = null;
        var path = atom.Path;
        var name = target.Selector is null
            ? path.SubAttribute
            : path.Attribute;

        if (target.Selector is not null
            && (path.SubAttribute is not null
                || (path.Schema is not null
                    && !string.Equals(path.Schema, target.Schema.Id, StringComparison.OrdinalIgnoreCase))))
        {
            throw ScimSearchFields.Unsupported();
        }

        if (name is null
            && atom.Operation == ScimFilterOperator.Present)
        {
            return true;
        }

        if (!target.Parent.TryGetSubAttribute(name ?? ScimAttributeNames.Value, out var field))
        {
            throw ScimSearchFields.Unsupported();
        }

        leaf = field;

        return _request.CanReadField(target.Schema.Id, target.Field + "." + field.Name);
    }

    /// <summary>Translates the filter tree into one membership row predicate without recursion.</summary>
    private Expression Compose(
        ScimFilter predicate,
        MembershipField target,
        Dictionary<ScimAttributeFilter, ScimAttributeDefinition?> atoms,
        ParameterExpression edge,
        bool unassigned
    )
    {
        var evaluation = new Stack<(ScimFilter Node, bool Exit)>();
        var expressions = new Stack<Expression>();
        evaluation.Push((predicate, false));
        while (evaluation.TryPop(out var item))
        {
            if (target.SkipsUndefined(item.Node))
            {
                expressions.Push(Expression.Constant(false));
                continue;
            }

            switch (item.Node)
            {
                case ScimLogicalFilter logic when !item.Exit:
                    evaluation.Push((logic, true));
                    evaluation.Push((logic.Right, false));
                    evaluation.Push((logic.Left, false));
                    break;
                case ScimLogicalFilter logic:
                    var right = expressions.Pop();
                    var left = expressions.Pop();
                    expressions.Push(
                        logic.IsConjunction
                            ? Expression.AndAlso(left, right)
                            : Expression.OrElse(left, right));

                    break;
                case ScimNegatedFilter negated when !item.Exit:
                    evaluation.Push((negated, true));
                    evaluation.Push((negated.Operand, false));
                    break;
                case ScimNegatedFilter:
                    expressions.Push(Expression.Not(expressions.Pop()));
                    break;
                case ScimAttributeFilter atom:
                    expressions.Push(
                        atoms[atom] is { } leaf
                            ? Scalar(atom, leaf, edge, unassigned)
                            : Presence(target.Parent, target.Schema.Id, target.Field, edge));

                    break;
            }
        }

        return expressions.Pop();
    }

    private Expression Presence(
        ScimAttributeDefinition parent,
        string schemaId,
        string path,
        ParameterExpression row
    )
    {
        Expression present = Expression.Constant(false);
        foreach (var field in parent.SubAttributes.Where(f => _request.CanReadField(schemaId, path + "." + f.Name)))
        {
            var name = field.Name switch
            {
                ScimAttributeNames.Value => nameof(ScimMembershipSearchRow.ValueMatch),
                ScimAttributeNames.Ref => nameof(ScimMembershipSearchRow.ReferenceFragment),
                ScimAttributeNames.Type => nameof(ScimMembershipSearchRow.TypeMatch),
                ScimAttributeNames.Display => nameof(ScimMembershipSearchRow.DisplayMatch),
                _ => throw ScimSearchFields.Unsupported(),
            };

            var value = Expression.Property(row, name);
            present = Expression.OrElse(
                present,
                Expression.AndAlso(
                    Expression.NotEqual(value, Expression.Constant(null, typeof(string))),
                    Expression.NotEqual(value, Expression.Constant(string.Empty))));
        }

        return present;
    }

    private Expression Scalar(
        ScimAttributeFilter atom,
        ScimAttributeDefinition field,
        ParameterExpression row,
        bool requireAssigned
    )
    {
        var op = atom.Operation;
        var ordered = op is ScimFilterOperator.GreaterThan
            or ScimFilterOperator.GreaterThanOrEqual
            or ScimFilterOperator.LessThan
            or ScimFilterOperator.LessThanOrEqual;

        var fragment = op is ScimFilterOperator.Contains
            or ScimFilterOperator.StartsWith
            or ScimFilterOperator.EndsWith;

        var column = field.Name switch
        {
            ScimAttributeNames.Value => ordered
                ? nameof(ScimMembershipSearchRow.ValueSort)
                : nameof(ScimMembershipSearchRow.ValueMatch),
            ScimAttributeNames.Type => ordered
                ? nameof(ScimMembershipSearchRow.TypeSort)
                : nameof(ScimMembershipSearchRow.TypeMatch),
            ScimAttributeNames.Display => ordered
                ? nameof(ScimMembershipSearchRow.DisplaySort)
                : nameof(ScimMembershipSearchRow.DisplayMatch),
            ScimAttributeNames.Ref when ordered => nameof(ScimMembershipSearchRow.ReferenceSort),
            ScimAttributeNames.Ref when fragment => nameof(ScimMembershipSearchRow.ReferenceFragment),
            ScimAttributeNames.Ref => nameof(ScimMembershipSearchRow.ReferenceMatch),
            _ => throw ScimSearchFields.Unsupported(),
        };

        var value = Expression.Property(row, column);
        if (op == ScimFilterOperator.Present
            || atom.Literal.ValueKind == JsonValueKind.Null)
        {
            var assigned = Expression.NotEqual(value, Expression.Constant(null, typeof(string)));
            if (op == ScimFilterOperator.Present)
            {
                return Expression.AndAlso(assigned, Expression.NotEqual(value, Expression.Constant(string.Empty)));
            }

            return requireAssigned || op == ScimFilterOperator.NotEqual
                ? assigned
                : Expression.Not(assigned);
        }

        var canonical = Canonical(atom.Literal.GetRequiredString(), field, fragment);
        var key = ordered
            ? ScimIdentitySearchKeys.Sort(canonical, field.CaseExact == true, ScimTextOrderOptions.Of(_context))
            : ScimIdentitySearchKeys.Match(canonical);

        return Expression.Invoke(ScimSqlStringComparison.Bind(op, key, _collation), value);
    }

    private string Canonical(
        string literal,
        ScimAttributeDefinition field,
        bool fragment
    )
    {
        if (field.Type != ScimAttributeType.Reference)
        {
            return ScimStringComparison.GetKey(literal, field.CaseExact == true);
        }

        return fragment
            ? literal
            : _validator.References.GetKey(literal, field);
    }

    /// <summary>The authorized membership attribute a filter is bound to.</summary>
    private readonly record struct MembershipField(
        ScimSchemaDefinition Schema,
        ScimAttributeDefinition Parent,
        string Field,
        ScimValuePathFilter? Selector,
        bool Multiple
    )
    {
        /// <summary>Reports a selector child that is undefined for this type in a multi-type search.</summary>
        public bool SkipsUndefined(
            ScimFilter node
        ) => Multiple && Selector is not null && ScimFilterBinder.IsUndefinedChild(node, Parent, Schema.Id);
    }
}
