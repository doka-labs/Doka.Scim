namespace Doka.Scim.Protocol.Filters;

internal static class ScimDecimalInteger
{
    internal static string Add(
        ReadOnlySpan<char> raw,
        int adjustment
    )
    {
        var negative = !raw.IsEmpty && raw[0] == '-';
        if (!raw.IsEmpty
            && raw[0] is '-' or '+')
        {
            raw = raw[1..];
        }

        raw = raw.TrimStart('0');
        if (raw.Length <= 18)
        {
            var value = raw.IsEmpty
                ? 0L
                : long.Parse(raw, CultureInfo.InvariantCulture);

            return ((negative
                    ? -value
                    : value)
                + adjustment).ToString(CultureInfo.InvariantCulture);
        }

        // WHY: The long operand dominates an Int32 adjustment. Decimal carry avoids parsing an unbounded integer.
        var digits = new char[raw.Length + 1];
        raw.CopyTo(digits.AsSpan(1));
        digits[0] = '0';
        var carry = negative
            ? -(long)adjustment
            : adjustment;

        for (var index = digits.Length - 1; carry != 0; index--)
        {
            var value = digits[index] - '0' + carry;
            var remainder = (value % 10 + 10) % 10;
            digits[index] = (char)('0' + remainder);
            carry = (value - remainder) / 10;
        }

        var magnitude = digits
            .AsSpan()
            .TrimStart('0');

        return negative
            ? string.Concat("-", magnitude)
            : magnitude.ToString();
    }
}
