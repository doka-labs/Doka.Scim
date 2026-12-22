namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimTypedSearchPredicate
{
    private readonly string _collation;
    private readonly DbContext _context;
    private readonly ScimAttributeOccurrences _occurrences;
    private readonly ScimIdentitySearchRequest _request;
    private readonly ScimFilterEvaluator _validator;

    public ScimTypedSearchPredicate(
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
        _occurrences = new ScimAttributeOccurrences(request, context, collation);
    }

    internal static bool IsStored(
        ScimIdentitySearchRequest request,
        ScimFilterPath path
    )
    {
        var type = request.ResourceType;
        if (path.Schema is not null
            && !string.Equals(path.Schema, type.BaseSchema.Id, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!type.TryResolveAttribute(type.BaseSchema.Id, path.Attribute, null, out var field))
        {
            throw ScimSearchFields.Unsupported();
        }

        return field.Name switch
        {
            ScimAttributeNames.Id
                or ScimAttributeNames.Meta
                or ScimAttributeNames.Schemas
                or ScimAttributeNames.ExternalId => false,
            ScimAttributeNames.Password or ScimAttributeNames.UserName or ScimAttributeNames.Active when
                type.BaseSchema.Id == ScimIdentitySchemas.User.Id => false,
            ScimAttributeNames.DisplayName when type.BaseSchema.Id == ScimIdentitySchemas.User.Id
                || type.BaseSchema.Id == ScimIdentitySchemas.Group.Id => false,
            ScimAttributeNames.Members when type.BaseSchema.Id == ScimIdentitySchemas.Group.Id => false,
            ScimAttributeNames.Groups when type.BaseSchema.Id == ScimIdentitySchemas.User.Id
                || type.BaseSchema.Id == ScimDeviceSchemas.Device.Id
                || type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id => false,
            _ => true,
        };
    }

    internal Expression Bind(
        ScimFilter filter,
        ParameterExpression resource,
        bool multiple = false
    )
    {
        var pending = new Stack<(ScimFilter Node, ScimOccurrenceField? Scope)>();
        pending.Push((filter, null));
        while (pending.TryPop(out var entry))
        {
            if (multiple
                && entry.Scope is { } parent
                && ScimFilterBinder.IsUndefinedChild(entry.Node, parent.Attribute, parent.Schema))
            {
                continue;
            }

            switch (entry.Node)
            {
                case ScimLogicalFilter logic:
                    pending.Push((logic.Right, entry.Scope));
                    pending.Push((logic.Left, entry.Scope));
                    break;
                case ScimNegatedFilter negated:
                    pending.Push((negated.Operand, entry.Scope));
                    break;
                case ScimValuePathFilter selector:
                    if (entry.Scope is null
                        && !IsStored(_request, selector.Path))
                    {
                        throw ScimSearchFields.Unsupported();
                    }

                    pending.Push((selector.Predicate, Resolve(selector.Path, entry.Scope)));
                    break;
                case ScimAttributeFilter atom:
                    _ = ResolveAtom(atom, entry.Scope);
                    break;
            }
        }

        _ = _validator.Bind(filter, _request.ResourceType, multiple);

        return Visit(filter, resource, null, null, multiple);
    }

    private Expression Visit(
        ScimFilter filter,
        ParameterExpression resource,
        ScimOccurrenceField? parent,
        ParameterExpression? element,
        bool multiple
    )
    {
        var pending = new Stack<Step>();
        var expressions = new Stack<Expression>();
        pending.Push(new Step(filter, parent, element));
        while (pending.TryPop(out var step))
        {
            if (multiple
                && step.Scope is { } enclosing
                && ScimFilterBinder.IsUndefinedChild(step.Node, enclosing.Attribute, enclosing.Schema))
            {
                expressions.Push(Expression.Constant(false));
                continue;
            }

            switch (step.Node)
            {
                case ScimLogicalFilter logic when !step.Exit:
                    pending.Push(step with { Exit = true });
                    pending.Push(step with { Node = logic.Right });
                    pending.Push(step with { Node = logic.Left });
                    break;
                case ScimLogicalFilter logic:
                    var right = expressions.Pop();
                    var left = expressions.Pop();
                    expressions.Push(
                        logic.IsConjunction
                            ? Expression.AndAlso(left, right)
                            : Expression.OrElse(left, right));

                    break;
                case ScimNegatedFilter negated when !step.Exit:
                    pending.Push(step with { Exit = true });
                    pending.Push(step with { Node = negated.Operand });
                    break;
                case ScimNegatedFilter:
                    expressions.Push(Expression.Not(expressions.Pop()));
                    break;
                case ScimValuePathFilter path when !step.Exit:
                    var node = Expression.Parameter(typeof(ScimAttributeRecord), "element");
                    pending.Push(
                        step with
                        {
                            Exit = true,
                            Selected = node,
                        });

                    pending.Push(new Step(path.Predicate, Resolve(path.Path, step.Scope), node));
                    break;
                case ScimValuePathFilter path:
                    var collection = Resolve(path.Path, step.Scope);
                    var visible = VisibleComplex(collection, resource, step.Selected, collection, present: false);
                    expressions.Push(
                        _occurrences.Any(
                            collection,
                            resource,
                            step.Element,
                            step.Selected
                            ?? throw new InvalidOperationException("A value path runs inside a selected element."),
                            Expression.AndAlso(expressions.Pop(), visible),
                            step.Scope));

                    break;
                case ScimAttributeFilter atom:
                    expressions.Push(Test(atom, resource, step.Scope, step.Element));
                    break;
                default:
                    throw ScimSearchFields.Unsupported();
            }
        }

        return expressions.Pop();
    }

    private Expression Test(
        ScimAttributeFilter atom,
        ParameterExpression resource,
        ScimOccurrenceField? parent,
        ParameterExpression? element
    )
    {
        var field = ResolveAtom(atom, parent);
        if (ScimManagerDisplayQuery.Applies(field.Schema, field.Path))
        {
            return ScimManagerDisplayQuery.Bind(_context, _request, _collation, atom, resource);
        }

        if (field.Attribute.Type == ScimAttributeType.Complex)
        {
            var presence = atom.Operation == ScimFilterOperator.Present;
            var assigned = VisibleComplex(field, resource, element, parent, presence);

            return atom.Operation == ScimFilterOperator.Equal
                ? Expression.Not(assigned)
                : assigned;
        }

        var row = Expression.Parameter(typeof(ScimAttributeRecord), "attribute");
        if (atom.Literal.ValueKind == JsonValueKind.Null
            && atom.Operation is ScimFilterOperator.Equal or ScimFilterOperator.NotEqual)
        {
            var assigned = _occurrences.Any(
                field,
                resource,
                element,
                row,
                Expression.Property(row, nameof(ScimAttributeRecord.HasAssignedValue)),
                parent);

            return atom.Operation == ScimFilterOperator.Equal
                ? Expression.Not(assigned)
                : assigned;
        }

        var condition = ScimTypedScalarPredicate.Bind(
            field.Attribute,
            atom,
            _validator.References,
            _collation,
            ScimTextOrderOptions.Of(_context));

        return _occurrences.Any(field, resource, element, row, Expression.Invoke(condition, row), parent);
    }

    private Expression VisibleComplex(
        ScimOccurrenceField field,
        ParameterExpression resource,
        ParameterExpression? element,
        ScimOccurrenceField? parent,
        bool present
    )
    {
        var assigned = _occurrences.AnyVisibleLeaf(field, resource, element, parent, present);
        if (field.Schema != ScimIdentitySchemas.EnterpriseUser.Id
            || field.Path != ScimAttributeNames.Manager
            || !_request.CanReadField(field.Schema, ScimAttributePaths.ManagerDisplayName)
            || (_request.CanReadField(field.Schema, ScimAttributePaths.ManagerValue)
                && _request.CanReadField(field.Schema, ScimAttributePaths.ManagerRef)))
        {
            return assigned;
        }

        var display = new ScimAttributeFilter(
            new ScimFilterPath(field.Schema, ScimAttributeNames.Manager, ScimAttributeNames.DisplayName),
            ScimFilterOperator.Present,
            default);

        return Expression.OrElse(
            assigned,
            ScimManagerDisplayQuery.Bind(_context, _request, _collation, display, resource));
    }

    private ScimOccurrenceField ResolveAtom(
        ScimAttributeFilter atom,
        ScimOccurrenceField? parent
    )
    {
        var field = Resolve(atom.Path, parent);
        if (atom.ImplicitValue(field.Attribute) is { } child)
        {
            field = Child(field, child);
        }

        return field;
    }

    private ScimOccurrenceField Resolve(
        ScimFilterPath path,
        ScimOccurrenceField? parent
    )
    {
        var type = _request.ResourceType;
        ScimOccurrenceField field;
        if (parent is not null)
        {
            if ((path.Schema is not null
                    && !string.Equals(path.Schema, parent.Schema, StringComparison.OrdinalIgnoreCase))
                || !parent.Attribute.TryGetSubAttribute(path.Attribute, out var child))
            {
                throw ScimSearchFields.Unsupported();
            }

            field = Child(parent, child);
        }
        else
        {
            var schema = path.ResolveSchema(type)
                    ?.Id
                ?? throw ScimSearchFields.Unsupported();

            if (!(_request.CanReadSchema?.Invoke(schema) ?? schema == type.BaseSchema.Id))
            {
                throw Denied();
            }

            if (!type.TryResolveAttribute(schema, path.Attribute, null, out var definition))
            {
                throw ScimSearchFields.Unsupported();
            }

            field = Authorize(new ScimOccurrenceField(schema, definition.Name, definition));
        }

        if (path.SubAttribute is null)
        {
            return field;
        }

        return field.Attribute.TryGetSubAttribute(path.SubAttribute, out var leaf)
            ? Child(field, leaf)
            : throw ScimSearchFields.Unsupported();
    }

    private ScimOccurrenceField Child(
        ScimOccurrenceField field,
        ScimAttributeDefinition child
    ) => Authorize(new ScimOccurrenceField(field.Schema, field.Path + "." + child.Name, child));

    private ScimOccurrenceField Authorize(
        ScimOccurrenceField field
    ) => _request.CanReadField(field.Schema, field.Path) && Visible(field.Attribute)
        ? field
        : throw Denied();

    private static bool Visible(
        ScimAttributeDefinition field
    ) => field.Mutability != ScimMutability.WriteOnly
        && field.Returned != ScimReturned.Never
        && !field.RequiresProtectedStorage;

    private static ScimProtocolException Denied() => new(
        ScimHttpStatusCodes.Forbidden,
        null,
        "The search is outside the authorized field scope.");

    private sealed record Step(
        ScimFilter Node,
        ScimOccurrenceField? Scope,
        ParameterExpression? Element,
        bool Exit = false,
        ParameterExpression? Selected = null
    );
}
