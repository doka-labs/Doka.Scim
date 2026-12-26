namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimSearchPredicate
{
    private readonly string _collation;
    private readonly DbContext _context;
    private readonly ScimDeviceCredentialStore? _devices;
    private readonly bool _multiple;
    private readonly IScimUserNamePreparation _names;
    private readonly ScimIdentitySearchRequest _request;
    private readonly ScimFilterEvaluator _validator;

    public ScimSearchPredicate(
        ScimIdentitySearchRequest request,
        IScimUserNamePreparation names,
        string collation,
        DbContext context,
        ScimDeviceCredentialStore? devices,
        bool multiple,
        ScimFilterEvaluator validator
    )
    {
        _request = request;
        _names = names;
        _collation = collation;
        _context = context;
        _devices = devices;
        _multiple = multiple;
        _validator = validator;
    }

    /// <summary>
    ///     Builds the predicate of a filter. The result is null when the filter names a field the request may not read.
    /// </summary>
    internal Expression<Func<ScimSearchRow, bool>>? Bind(
        ScimFilter filter
    )
    {
        var row = Expression.Parameter(typeof(ScimSearchRow), "row");

        return Visit(filter, row) is { } result
            ? Expression.Lambda<Func<ScimSearchRow, bool>>(result, row)
            : null;
    }

    private Expression? Visit(
        ScimFilter node,
        ParameterExpression row
    )
    {
        switch (node)
        {
            case ScimLogicalFilter logic:
                if (Visit(logic.Left, row) is not { } left
                    || Visit(logic.Right, row) is not { } right)
                {
                    return null;
                }

                return logic.IsConjunction
                    ? Expression.AndAlso(left, right)
                    : Expression.OrElse(left, right);
            case ScimNegatedFilter negated:
                return Visit(negated.Operand, row) is { } operand
                    ? Expression.Not(operand)
                    : null;
            case ScimValuePathFilter selector when ScimMembershipReference.Applies(_request, selector.Path):
                return new ScimMembershipSearchPredicate(_request, _context, _collation, _validator).Bind(
                    selector,
                    row,
                    _multiple);
            case ScimAttributeFilter atom when ScimDeviceSchemas.TryGetPairingSchema(
                    _request.ResourceType,
                    atom.Path.Schema,
                    out var ble,
                    out var pairing)
                && atom.Path.SubAttribute is null
                && pairing.TryGetAttribute(atom.Path.Attribute, out var member):
                if (ScimDeviceSchemas.IsExplicitNullMarker(pairing, member))
                {
                    if (!ScimPairingQuery.CanReadField(_request, ble.Id, pairing.Id, member.Name))
                    {
                        return null;
                    }

                    _ = _validator.Bind(atom, _request.ResourceType);

                    return Expression.Constant(
                        atom is { Operation: ScimFilterOperator.Equal, Literal.ValueKind: JsonValueKind.Null });
                }

                return ScimPairingQuery.Bind(
                    _request,
                    _context,
                    _devices,
                    atom,
                    row,
                    ble,
                    pairing,
                    member,
                    _validator,
                    _collation);
            case ScimAttributeFilter atom when ScimMembershipReference.Applies(_request, atom.Path):
                return new ScimMembershipSearchPredicate(_request, _context, _collation, _validator).Bind(atom, row);
            case ScimValuePathFilter selector:
                return new ScimTypedSearchPredicate(_request, _context, _collation, _validator).Bind(
                    selector,
                    row,
                    _multiple);
            case ScimAttributeFilter atom:
                if (ScimTypedSearchPredicate.IsStored(_request, atom.Path))
                {
                    return new ScimTypedSearchPredicate(_request, _context, _collation, _validator).Bind(atom, row);
                }

                return Atom(atom, row);
            default:
                throw ScimSearchFields.Unsupported();
        }
    }

    private InvocationExpression? Atom(
        ScimAttributeFilter atom,
        ParameterExpression row
    )
    {
        if (ScimSearchFields.Resolve(_request, atom.Path) is not { } field)
        {
            return null;
        }

        // WHY: Resolve authorization before evaluating or preparing a client-supplied literal.
        _ = _validator.Bind(atom, _request.ResourceType);
        if (field == ScimSearchField.Active)
        {
            return At(Active(atom), row);
        }

        if (field is ScimSearchField.Created or ScimSearchField.Modified)
        {
            var expression = Time(atom, field);
            return At(expression, row);
        }

        var order = atom.Operation is ScimFilterOperator.LessThan
            or ScimFilterOperator.LessThanOrEqual
            or ScimFilterOperator.GreaterThan
            or ScimFilterOperator.GreaterThanOrEqual;

        var key = Column(field, order);
        var value = Expression.Invoke(key, row);
        var fragment = atom.Operation is ScimFilterOperator.Contains
            or ScimFilterOperator.StartsWith
            or ScimFilterOperator.EndsWith;

        var literal = atom.Literal.ValueKind == JsonValueKind.String
            ? atom.Literal.GetString()
            : null;

        var prepared = literal is null
            ? null
            : field switch
            {
                ScimSearchField.UserName => PreparedName(literal, fragment),
                ScimSearchField.DisplayName => ScimStringComparison.GetKey(literal, false),
                _ => literal,
            };

        var expected = order
            ? ScimIdentitySearchKeys.Sort(
                prepared,
                field is ScimSearchField.Id or ScimSearchField.ExternalId,
                ScimTextOrderOptions.Of(_context))
            : ScimIdentitySearchKeys.Match(prepared);

        if (field == ScimSearchField.UserName
            && atom.Operation == ScimFilterOperator.Equal
            && prepared is not null)
        {
            var claim = ScimIdentityReservation.KeyFor(_request.Scope.TenantId, _request.Scope.SourceId, prepared);
            var matches = _context
                .Set<ScimUser>()
                .Where(user => user.ScopedNameKey == claim
                    && EF.Functions.Collate(user.UserNameMatch, _collation) == expected)
                .Select(user => user.StorageKey);

            return At(item => matches.Contains(item.Resource.StorageKey), row);
        }

        if (atom.Operation == ScimFilterOperator.Equal
            && prepared is not null)
        {
            return Expression.Invoke(Exact(field, prepared), row);
        }

        var operation = atom.Operation switch
        {
            ScimFilterOperator.Present => v => v != null && v != "",
            ScimFilterOperator.Equal when expected is null => v => v == null,
            ScimFilterOperator.NotEqual when expected is null => v => v != null,
            _ => ScimSqlStringComparison.Bind(atom.Operation, expected, _collation),
        };

        return Expression.Invoke(operation, value);
    }

    // WHY: The indexed key finds the row and the match key decides, so the SCIM comparison rules stay in one place.
    private Expression<Func<ScimSearchRow, bool>> Exact(
        ScimSearchField field,
        string prepared
    )
    {
        var key = ScimIdentitySearchKeys.Exact(_request.Scope, prepared);
        var expected = ScimIdentitySearchKeys.Match(prepared);

        return field switch
        {
            ScimSearchField.Id => row => row.Resource.StorageKey == key
                && EF.Functions.Collate(row.Resource.IdMatch, _collation) == expected,
            ScimSearchField.ExternalId => row => row.Resource.ExternalKey == key
                && row.Resource.ExternalMatch != null
                && EF.Functions.Collate(row.Resource.ExternalMatch, _collation) == expected,
            ScimSearchField.DisplayName => row => row.Resource.DisplayKey == key
                && row.Resource.DisplayMatch != null
                && EF.Functions.Collate(row.Resource.DisplayMatch, _collation) == expected,
            _ => throw ScimSearchFields.Unsupported(),
        };
    }

    private static Expression<Func<ScimSearchRow, string?>> Column(
        ScimSearchField field,
        bool sort
    ) => (field, sort) switch
    {
        (ScimSearchField.Id, true) => row => row.Resource.IdSort,
        (ScimSearchField.Id, false) => row => row.Resource.IdMatch,
        (ScimSearchField.ExternalId, true) => row => row.Resource.ExternalSort,
        (ScimSearchField.ExternalId, false) => row => row.Resource.ExternalMatch,
        (ScimSearchField.DisplayName, true) => row => row.Resource.DisplaySort,
        (ScimSearchField.DisplayName, false) => row => row.Resource.DisplayMatch,
        (ScimSearchField.UserName, true) => row => row.UserNameSort,
        (ScimSearchField.UserName, false) => row => row.UserNameMatch,
        _ => throw ScimSearchFields.Unsupported(),
    };

    private static Expression<Func<ScimSearchRow, bool>> Active(
        ScimAttributeFilter atom
    )
    {
        if (atom.Operation == ScimFilterOperator.Present
            || atom.Literal.ValueKind == JsonValueKind.Null)
        {
            return atom.Operation == ScimFilterOperator.Equal
                ? row => row.Active == null
                : row => row.Active != null;
        }

        var expected = atom.Literal.GetBoolean();

        return atom.Operation == ScimFilterOperator.Equal
            ? row => row.Active == expected
            : row => row.Active.HasValue && row.Active != expected;
    }

    private static Expression<Func<ScimSearchRow, bool>> Time(
        ScimAttributeFilter atom,
        ScimSearchField field
    )
    {
        if (atom.Operation == ScimFilterOperator.Present
            || atom.Literal.ValueKind == JsonValueKind.Null)
        {
            var result = atom.Operation != ScimFilterOperator.Equal;
            return _ => result;
        }

        var ticks = ScimTimePredicate.Bind(atom.Operation, atom.Literal);
        var row = Expression.Parameter(typeof(ScimSearchRow), "row");
        Expression<Func<ScimSearchRow, long>> column = field == ScimSearchField.Created
            ? item => item.Resource.CreatedUtcTicks
            : item => item.ModifiedUtcTicks;

        return Expression.Lambda<Func<ScimSearchRow, bool>>(
            Expression.Invoke(ticks, Expression.Invoke(column, row)),
            row);
    }

    private string PreparedName(
        string literal,
        bool fragment
    )
    {
        var valid = fragment
            ? _names.TryGetFragmentComparisonKey(literal, out var key)
            : _names.TryGetComparisonKey(literal, out key);

        return valid && key is not null
            ? key
            : throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                "The comparison literal is invalid for this attribute.");
    }

    private static InvocationExpression At(
        Expression<Func<ScimSearchRow, bool>> predicate,
        ParameterExpression row
    ) => Expression.Invoke(predicate, row);
}
