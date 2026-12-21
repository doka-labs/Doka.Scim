namespace Doka.EntityFrameworkCore.Scim;

internal static class ScimOrderedValues
{
    internal static byte[] ForNumber(
        string lexeme
    )
    {
        var number = new ScimNumericComparison(lexeme);
        if (number.Sign == 0)
        {
            return [1];
        }

        var magnitude = EncodeInteger(number.Order);
        var significant = number.Digits;
        var result = new byte[1 + magnitude.Length + significant.Length + 1];
        result[0] = number.Sign < 0
            ? (byte)0
            : (byte)2;

        magnitude.CopyTo(result, 1);
        for (var i = 0; i < significant.Length; i++)
        {
            result[1 + magnitude.Length + i] = (byte)(significant[i] - '0' + 1);
        }

        // WHY: A trailing zero orders a shorter positive significand before its proper extensions.
        if (number.Sign < 0)
        {
            Complement(result.AsSpan(1));
        }

        return result;
    }

    internal static (byte[] Order, bool HasTimeZone) ForDateTime(
        string lexeme,
        int shiftMinutes = 0
    )
    {
        var text = lexeme.AsSpan();
        var yearEnd = text.IndexOf('T') - 6;
        var year = text[..yearEnd]
            .ToString();

        var month = Pair(text, yearEnd + 1);
        var day = Pair(text, yearEnd + 4);
        var time = yearEnd + 7;
        var hours = Pair(text, time);
        var minutes = Pair(text, time + 3);
        var seconds = Pair(text, time + 6);
        var suffix = text[(time + 8)..];
        var zone = suffix.IndexOfAny('Z', '+', '-');
        var offsetMinutes = zone < 0 || suffix[zone] == 'Z'
            ? 0
            : OffsetSign(suffix[zone]) * (Pair(suffix, zone + 1) * 60 + Pair(suffix, zone + 4));

        var fraction = (zone < 0
                ? suffix
                : suffix[..zone])
            .TrimStart('.')
            .TrimEnd('0');

        // WHY: Gregorian leap rules repeat every 400 years. Shift only the bounded rollover back into the original
        // year.
        var yearMod400 = 0;
        foreach (var digit in year
            .AsSpan()
            .TrimStart('-'))
        {
            yearMod400 = (yearMod400 * 10 + digit - '0') % 400;
        }

        var surrogate = 2000
            + (year[0] == '-'
                ? (400 - yearMod400) % 400
                : yearMod400);

        var adjusted = new DateTime(
                surrogate,
                month,
                day,
                0,
                0,
                0,
                DateTimeKind.Unspecified)
            .AddMinutes(hours * 60 + minutes - offsetMinutes + shiftMinutes)
            .AddSeconds(seconds);

        var encodedYear = EncodeInteger(ScimDecimalInteger.Add(year, adjusted.Year - surrogate));
        var result = new byte[encodedYear.Length + 5 + fraction.Length];
        encodedYear.CopyTo(result, 0);
        var position = encodedYear.Length;
        result[position++] = (byte)adjusted.Month;
        result[position++] = (byte)adjusted.Day;
        result[position++] = (byte)adjusted.Hour;
        result[position++] = (byte)adjusted.Minute;
        result[position++] = (byte)adjusted.Second;
        foreach (var digit in fraction)
        {
            result[position++] = (byte)(digit - '0');
        }

        return (result, zone >= 0);
    }

    private static int Pair(
        ReadOnlySpan<char> text,
        int start
    ) => (text[start] - '0') * 10 + text[start + 1] - '0';

    private static byte[] EncodeInteger(
        string value
    )
    {
        var negative = value[0] == '-';
        var digits = value.AsSpan(
            negative
                ? 1
                : 0);

        var result = new byte[5 + digits.Length];
        result[0] = negative
            ? (byte)0
            : (byte)1;

        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(1), digits.Length);
        Encoding.ASCII.GetBytes(digits, result.AsSpan(5));
        if (negative)
        {
            Complement(result.AsSpan(1));
        }

        return result;
    }

    private static void Complement(
        Span<byte> bytes
    )
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)~bytes[i];
        }
    }

    private static int OffsetSign(
        char sign
    ) => sign == '+'
        ? 1
        : -1;
}
