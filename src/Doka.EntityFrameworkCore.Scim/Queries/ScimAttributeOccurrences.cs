namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimAttributeOccurrences
{
    private readonly string _collation;
    private readonly DbContext _context;
    private readonly ScimIdentitySearchRequest _request;

    public ScimAttributeOccurrences(
        ScimIdentitySearchRequest request,
        DbContext context,
        string collation
    )
    {
        _request = request;
        _context = context;
        _collation = collation;
    }

    internal Expression AnyVisibleLeaf(
        ScimOccurrenceField field,
        ParameterExpression resource,
        ParameterExpression? element,
        ScimOccurrenceField? parent,
        bool present
    ) => AnyLeaf(ReadableLeaves(field, out _), resource, element, parent, present);

    private Expression AnyLeaf(
        List<ScimOccurrenceField> leaves,
        ParameterExpression resource,
        ParameterExpression? element,
        ScimOccurrenceField? parent,
        bool present
    )
    {
        Expression result = Expression.Constant(false);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < leaves.Count; index++)
        {
            var child = leaves[index];
            var row = Expression.Parameter(typeof(ScimAttributeRecord), "occurrence");
            var flag = present
                ? nameof(ScimAttributeRecord.HasPresentValue)
                : nameof(ScimAttributeRecord.HasAssignedValue);

            result = Expression.OrElse(
                result,
                Any(child, resource, element, row, Expression.Property(row, flag), parent));
        }

        return result;
    }

    internal IQueryable<ScimAttributeRecord>? RestrictedSortParents(
        ScimOccurrenceField field
    )
    {
        if (!field.Attribute.MultiValued)
        {
            return null;
        }

        var leaves = ReadableLeaves(field, out var restricted);
        var element = Expression.Parameter(typeof(ScimAttributeRecord), "element");
        var typed = VisibleElement(field, element);
        if (!restricted
            && typed is null)
        {
            return null;
        }

        var visible = AnyLeaf(leaves, element, element, field, present: false);
        if (typed is not null)
        {
            visible = Expression.AndAlso(typed, visible);
        }

        var key = ScimIdentityReservation.KeyFor(_request.ResourceType.Name, field.Schema, field.Path);
        var records = _context.Set<ScimAttributeRecord>();
        var parents = records
            .Where(record => record.FieldKey == key)
            .Where(Expression.Lambda<Func<ScimAttributeRecord, bool>>(visible, element));

        var primaryKey = field.Attribute.TryGetSubAttribute(ScimAttributeNames.Primary, out var primary)
            && primary.Type == ScimAttributeType.Boolean
                ? ScimIdentityReservation.KeyFor(
                    _request.ResourceType.Name,
                    field.Schema,
                    field.Path + "." + primary.Name)
                : null;

        return parents.Where(parent => parent.NodeNumber
            == parents
                .Where(other => other.StorageKey == parent.StorageKey)
                .OrderByDescending(other => records.Any(flag => flag.StorageKey == other.StorageKey
                    && flag.ParentNumber == other.NodeNumber
                    && flag.FieldKey == primaryKey
                    && flag.BooleanValue == true))
                .ThenBy(other => other.Position)
                .ThenBy(other => other.NodeNumber)
                .Select(other => other.NodeNumber)
                .First());
    }

    private List<ScimOccurrenceField> ReadableLeaves(
        ScimOccurrenceField field,
        out bool restricted
    )
    {
        restricted = false;
        List<ScimOccurrenceField> leaves = [];
        var pending = new Stack<ScimOccurrenceField>();
        pending.Push(field);
        while (pending.TryPop(out var branch))
        {
            foreach (var attribute in branch.Attribute.SubAttributes)
            {
                var path = branch.Path + "." + attribute.Name;
                if (!_request.CanReadField(branch.Schema, path)
                    || attribute.RequiresProtectedStorage
                    || attribute.Mutability == ScimMutability.WriteOnly
                    || attribute.Returned == ScimReturned.Never)
                {
                    restricted = true;
                    continue;
                }

                var child = new ScimOccurrenceField(branch.Schema, path, attribute);
                if (attribute.Type == ScimAttributeType.Complex)
                {
                    pending.Push(child);
                    continue;
                }

                leaves.Add(child);
            }
        }

        return leaves;
    }

    internal MethodCallExpression Any(
        ScimOccurrenceField field,
        ParameterExpression resource,
        ParameterExpression? parent,
        ParameterExpression row,
        Expression test,
        ScimOccurrenceField? scope
    )
    {
        var key = ScimIdentityReservation.KeyFor(_request.ResourceType.Name, field.Schema, field.Path);
        Expression<Func<ScimAttributeRecord, bool>> applies = attribute => attribute.FieldKey == key;
        var owner = resource.Type == typeof(ScimAttributeRecord)
            ? (Expression)resource
            : Expression.Property(resource, nameof(ScimSearchRow.Resource));

        Expression body = Expression.AndAlso(
            Expression.Invoke(applies, row),
            Expression.Equal(
                Expression.Property(row, nameof(ScimAttributeRecord.StorageKey)),
                Expression.Property(owner, nameof(ScimAttributeRecord.StorageKey))));

        if (parent is not null)
        {
            var depth = field
                    .Path
                    .AsSpan(
                        (scope ?? throw new InvalidOperationException("A nested field names its scope.")).Path.Length
                        + 1)
                    .Count('.')
                + 1;

            Expression<Func<ScimAttributeRecord, ScimAttributeRecord, bool>> owns = (child, container)
                => child.StorageKey == container.StorageKey && child.ParentNumber == container.NodeNumber;

            Expression child = row;
            var links = new List<(ParameterExpression Node, Expression Predicate)>();
            for (var i = 1; i < depth; i++)
            {
                var ancestor = Expression.Parameter(typeof(ScimAttributeRecord), "ancestor");
                links.Add((ancestor, Expression.Invoke(owns, child, ancestor)));
                child = ancestor;
            }

            Expression relationship = Expression.Invoke(owns, child, parent);
            for (var i = links.Count - 1; i >= 0; i--)
            {
                var (node, predicate) = links[i];
                relationship = Exists(node, Expression.AndAlso(predicate, relationship));
            }

            body = Expression.AndAlso(body, relationship);
        }

        if (parent is null
            && ElementOf(field, row) is { } visible)
        {
            body = Expression.AndAlso(body, visible);
        }

        return Exists(row, Expression.AndAlso(body, test));
    }

    /// <summary>
    ///     Tests that a row of a typed multi-valued attribute, or of one of its sub-attributes, belongs to an element
    ///     the channel of the request may read, or returns null when the channel may read every element.
    /// </summary>
    private MethodCallExpression? ElementOf(
        ScimOccurrenceField field,
        ParameterExpression row
    )
    {
        var dot = field.Path.IndexOf('.', StringComparison.Ordinal);
        var name = dot < 0
            ? field.Path
            : field.Path[..dot];

        if (!_request.ResourceType.TryResolveAttribute(field.Schema, name, null, out var attribute))
        {
            return null;
        }

        var top = new ScimOccurrenceField(field.Schema, attribute.Name, attribute);
        if (dot < 0)
        {
            return VisibleElement(top, row);
        }

        var element = Expression.Parameter(typeof(ScimAttributeRecord), "owner");
        if (VisibleElement(top, element) is not { } visible)
        {
            return null;
        }

        var key = ScimIdentityReservation.KeyFor(_request.ResourceType.Name, top.Schema, top.Path);
        Expression<Func<ScimAttributeRecord, ScimAttributeRecord, bool>> owns = (child, owner)
            => owner.FieldKey == key && owner.StorageKey == child.StorageKey && owner.NodeNumber == child.ParentNumber;

        return Exists(element, Expression.AndAlso(Expression.Invoke(owns, row, element), visible));
    }

    /// <summary>
    ///     Tests that an element row of a typed multi-valued attribute carries a type value the channel of the
    ///     request may read, or returns null when the channel may read every element.
    /// </summary>
    /// <remarks>
    ///     WHY: An element of another type does not exist for the channel, so a filter or a sort that reached it would
    ///     reveal its value. The type is compared like a filter on it, so that both databases agree.
    /// </remarks>
    private MethodCallExpression? VisibleElement(
        ScimOccurrenceField field,
        Expression element
    )
    {
        var type = _request.ResourceType;
        if (!ScimChannelElements.IsTyped(field.Attribute)
            || ScimChannelElements.Types(_request.Scope, type, field.Schema, field.Path, false) is not { } readable
            || !field.Attribute.TryGetSubAttribute(ScimAttributeNames.Type, out var typeField))
        {
            return null;
        }

        var references = ScimTypedScalarPredicate.References(null, type, null);
        var row = Expression.Parameter(typeof(ScimAttributeRecord), "elementType");
        Expression granted = Expression.Constant(false);
        foreach (var value in readable.Order(StringComparer.Ordinal))
        {
            var atom = new ScimAttributeFilter(
                new ScimFilterPath(field.Schema, field.Path, typeField.Name),
                ScimFilterOperator.Equal,
                JsonSerializer.SerializeToElement(value));

            granted = Expression.OrElse(
                granted,
                Expression.Invoke(
                    ScimTypedScalarPredicate.Bind(
                        typeField,
                        atom,
                        references,
                        _collation,
                        ScimTextOrderOptions.Of(_context)),
                    row));
        }

        var key = ScimIdentityReservation.KeyFor(type.Name, field.Schema, field.Path + "." + typeField.Name);
        Expression<Func<ScimAttributeRecord, ScimAttributeRecord, bool>> describes = (typeRow, owner)
            => typeRow.FieldKey == key
            && typeRow.StorageKey == owner.StorageKey
            && typeRow.ParentNumber == owner.NodeNumber;

        return Exists(row, Expression.AndAlso(Expression.Invoke(describes, row, element), granted));
    }

    private MethodCallExpression Exists(
        ParameterExpression row,
        Expression condition
    )
    {
        var predicate = Expression.Lambda<Func<ScimAttributeRecord, bool>>(condition, row);

        return Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Any),
            [typeof(ScimAttributeRecord)],
            ((IQueryable<ScimAttributeRecord>)_context.Set<ScimAttributeRecord>()).Expression,
            predicate);
    }
}
