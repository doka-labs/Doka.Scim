namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimTimePredicate
{
    internal static Expression<Func<long, bool>> Bind(
        ScimFilterOperator op,
        JsonElement literal
    )
    {
        // WHY: Only the literal is evaluated locally. Fractional precision and timezone uncertainty become UTC tick
        // boundaries in SQL.
        var compare = ScimFilterEvaluator.BindUtcInstantComparison(literal);
        var lower = First(ticks => compare(ticks) is not < 0);
        var upper = First(ticks => compare(ticks) > 0);
        var exact = lower <= DateTime.MaxValue.Ticks && compare(lower) == 0;

        return op switch
        {
            ScimFilterOperator.Equal => ticks => exact && ticks == lower,
            ScimFilterOperator.NotEqual => ticks => !exact || ticks != lower,
            ScimFilterOperator.GreaterThan => ticks => ticks >= upper,
            ScimFilterOperator.GreaterThanOrEqual => ticks => ticks >= upper || (exact && ticks == lower),
            ScimFilterOperator.LessThan => ticks => ticks < lower,
            ScimFilterOperator.LessThanOrEqual => ticks => ticks < lower || (exact && ticks == lower),
            ScimFilterOperator.Present
                or ScimFilterOperator.Contains
                or ScimFilterOperator.StartsWith
                or ScimFilterOperator.EndsWith => throw ScimSearchFields.Unsupported(),
            _ => throw ScimSearchFields.Unsupported(),
        };
    }

    private static long First(
        Func<long, bool> predicate
    )
    {
        long left = 0, right = DateTime.MaxValue.Ticks + 1;
        while (left < right)
        {
            var middle = left + (right - left) / 2;
            if (predicate(middle))
            {
                right = middle;
            }
            else
            {
                left = middle + 1;
            }
        }

        return left;
    }
}
