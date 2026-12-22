namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimTypedScalarPredicate
{
    internal static Expression<Func<ScimAttributeRecord, bool>> Bind(
        ScimAttributeDefinition field,
        ScimAttributeFilter atom,
        ScimReferenceComparison references,
        string collation,
        ScimTextOrder order
    )
    {
        if (atom.Operation == ScimFilterOperator.Present)
        {
            return row => row.HasPresentValue;
        }

        var operation = atom.Operation;
        var substring = operation is ScimFilterOperator.Contains
            or ScimFilterOperator.StartsWith
            or ScimFilterOperator.EndsWith;

        var ordered = operation is ScimFilterOperator.GreaterThan
            or ScimFilterOperator.GreaterThanOrEqual
            or ScimFilterOperator.LessThan
            or ScimFilterOperator.LessThanOrEqual;

        string? key;
        Expression<Func<ScimAttributeRecord, string?>> column;
        switch (field.Type)
        {
            case ScimAttributeType.Text:
                var text = ScimStringComparison.GetKey(atom.Literal.GetRequiredString(), field.CaseExact == true);
                key = ordered
                    ? ScimIdentitySearchKeys.Sort(text, field.CaseExact == true, order)
                    : ScimIdentitySearchKeys.Match(text);

                column = ordered
                    ? row => row.ScalarSortKey
                    : row => row.ScalarMatchKey;

                break;
            case ScimAttributeType.Reference:
                var raw = atom.Literal.GetRequiredString();
                if (substring)
                {
                    key = ScimIdentitySearchKeys.Match(raw);
                    column = row => row.ScalarMatchKey;
                }
                else
                {
                    var canonical = references.GetKey(raw, field);
                    key = ordered
                        ? ScimIdentitySearchKeys.Sort(canonical, true, order)
                        : ScimIdentitySearchKeys.Match(canonical);

                    column = ordered
                        ? row => row.ScalarSortKey
                        : row => row.ReferenceMatchKey;
                }

                break;
            case ScimAttributeType.Binary:
                if (!ScimBinaryValue.TryDecode(field, atom.Literal.GetString(), out var bytes))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidFilter,
                        "The binary operand is outside the attribute's encoding contract.");
                }

                key = ScimAttributeRecord.MatchOctets(bytes);
                column = row => row.ScalarMatchKey;
                break;
            case ScimAttributeType.Boolean:
                var boolean = atom.Literal.GetBoolean();
                return operation == ScimFilterOperator.Equal
                    ? row => row.BooleanValue == boolean
                    : row => row.BooleanValue.HasValue && row.BooleanValue != boolean;
            case ScimAttributeType.WholeNumber or ScimAttributeType.FractionalNumber:
                key = Convert.ToHexString(ScimOrderedValues.ForNumber(atom.Literal.GetRawText()));
                column = row => row.ScalarSortKey;
                break;
            case ScimAttributeType.DateTime:
                return DateTime(atom, collation);
            default:
                throw ScimSearchFields.Unsupported();
        }

        return Compare(column, operation, key, collation);
    }

    internal static ScimReferenceComparison References(
        Uri? root,
        ScimResourceTypeDefinition type,
        IEnumerable<ScimResourceTypeDefinition>? declarations
    ) => new(root, ReferenceTypes(type, declarations));

    internal static IEnumerable<ScimResourceTypeDefinition> ReferenceTypes(
        ScimResourceTypeDefinition type,
        IEnumerable<ScimResourceTypeDefinition>? declarations
    )
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var routes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declared in (declarations ?? []).Prepend(type))
        {
            if (!names.Add(declared.Name))
            {
                continue;
            }

            routes.Add(ScimReferenceComparison.CollectionPrefix(declared));

            yield return declared;
        }

        foreach (var fallback in ScimResourceCatalog.Standard.ResourceTypes)
        {
            if (!names.Contains(fallback.Name)
                && !routes.Contains(ScimReferenceComparison.CollectionPrefix(fallback)))
            {
                yield return fallback;
            }
        }
    }

    private static Expression<Func<ScimAttributeRecord, bool>> DateTime(
        ScimAttributeFilter atom,
        string collation
    )
    {
        var lexeme = atom.Literal.GetRequiredString();
        var (key, zoned) = ScimOrderedValues.ForDateTime(lexeme);
        Expression<Func<ScimAttributeRecord, string?>> column = row => row.ScalarSortKey;
        var sameZone = Compare(column, atom.Operation, Convert.ToHexString(key), collation);
        var row = Expression.Parameter(typeof(ScimAttributeRecord), "dateTime");
        Expression<Func<ScimAttributeRecord, bool>> same = item => item.HasTimeZone == zoned;
        Expression different = atom.Operation switch
        {
            ScimFilterOperator.Equal => Expression.Constant(false),
            ScimFilterOperator.NotEqual => Expression.Constant(true),
            ScimFilterOperator.GreaterThan or ScimFilterOperator.GreaterThanOrEqual => Expression.Invoke(
                Compare(
                    column,
                    ScimFilterOperator.GreaterThan,
                    Convert.ToHexString(
                        ScimOrderedValues.ForDateTime(lexeme, 840)
                            .Order),
                    collation),
                row),
            _ => Expression.Invoke(
                Compare(
                    column,
                    ScimFilterOperator.LessThan,
                    Convert.ToHexString(
                        ScimOrderedValues.ForDateTime(lexeme, -840)
                            .Order),
                    collation),
                row),
        };

        return Expression.Lambda<Func<ScimAttributeRecord, bool>>(
            Expression.Condition(Expression.Invoke(same, row), Expression.Invoke(sameZone, row), different),
            row);
    }

    private static Expression<Func<ScimAttributeRecord, bool>> Compare(
        Expression<Func<ScimAttributeRecord, string?>> column,
        ScimFilterOperator op,
        string? expected,
        string collation
    )
    {
        var test = ScimSqlStringComparison.Bind(op, expected, collation);

        return Expression.Lambda<Func<ScimAttributeRecord, bool>>(
            Expression.Invoke(test, column.Body),
            column.Parameters);
    }
}
