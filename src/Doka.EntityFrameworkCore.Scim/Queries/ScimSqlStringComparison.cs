namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimSqlStringComparison
{
    internal static Expression<Func<string?, bool>> Bind(
        ScimFilterOperator op,
        string? expected,
        string collation
    )
    {
        return op switch
        {
            ScimFilterOperator.Equal => key => key != null && EF.Functions.Collate(key, collation) == expected,
            ScimFilterOperator.NotEqual => key => key != null && EF.Functions.Collate(key, collation) != expected,
            ScimFilterOperator.GreaterThan => key => key != null
                && EF
                    .Functions
                    .Collate(key, collation)
                    .CompareTo(expected)
                > 0,
            ScimFilterOperator.GreaterThanOrEqual => key => key != null
                && EF
                    .Functions
                    .Collate(key, collation)
                    .CompareTo(expected)
                >= 0,
            ScimFilterOperator.LessThan => key => key != null
                && EF
                    .Functions
                    .Collate(key, collation)
                    .CompareTo(expected)
                < 0,
            ScimFilterOperator.LessThanOrEqual => key => key != null
                && EF
                    .Functions
                    .Collate(key, collation)
                    .CompareTo(expected)
                <= 0,
            ScimFilterOperator.Contains or ScimFilterOperator.StartsWith or ScimFilterOperator.EndsWith => Substring(
                op,
                expected ?? throw new InvalidOperationException("The filter binder admits only a text substring."),
                collation),
            ScimFilterOperator.Present => throw ScimSearchFields.Unsupported(),
            _ => throw ScimSearchFields.Unsupported(),
        };
    }

    private static Expression<Func<string?, bool>> Substring(
        ScimFilterOperator op,
        string expected,
        string collation
    ) => op switch
    {
        ScimFilterOperator.Contains => key => key != null
            && EF
                .Functions
                .Collate(key, collation)
                .Contains(expected),
        ScimFilterOperator.StartsWith => key => key != null
            && EF
                .Functions
                .Collate(key, collation)
                .StartsWith(expected),
        _ => key => key != null
            && EF
                .Functions
                .Collate(key, collation)
                .EndsWith(expected),
    };
}
