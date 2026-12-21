namespace Doka.Scim.Protocol.Conditions;

internal static class ScimHttpDate
{
    private const DateTimeStyles Utc = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;

    internal static DateTimeOffset? Parse(
        IReadOnlyList<string?>? values,
        DateTimeOffset now
    )
    {
        if (values is not { Count: 1 }
            || values[0] is not { Length: > 0 } line)
        {
            return null;
        }

        var text = line
            .AsSpan()
            .Trim(" \t");

        var comma = text.IndexOf(',');
        if (comma > 3)
        {
            return ObsoleteRfc850(text, comma, now);
        }

        var format = comma switch
        {
            3 => "r",
            _ when text.Length == 24 && text[8] == ' ' => "ddd MMM  d HH:mm:ss yyyy",
            _ => "ddd MMM dd HH:mm:ss yyyy",
        };

        return ParseExact(
            text,
            format,
            comma == 3
                ? 23
                : 17);
    }

    private static DateTimeOffset? ObsoleteRfc850(
        ReadOnlySpan<char> text,
        int comma,
        DateTimeOffset now
    )
    {
        var date = text[(comma + 1)..];
        if (date.Length != 23
            || date[0] != ' '
            || date[7] != '-'
            || !int.TryParse(date.Slice(8, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var shortYear))
        {
            return null;
        }

        var limit = now.AddYears(50);
        var year = limit.Year / 100 * 100 + shortYear;
        var expanded = string.Concat(date[1..8], year.ToString("D4", CultureInfo.InvariantCulture), date[10..]);
        var candidate = ParseExact(expanded, "dd-MMM-yyyy HH:mm:ss 'GMT'", 18);
        if (candidate > limit)
        {
            expanded = string.Concat(date[1..8], (year - 100).ToString("D4", CultureInfo.InvariantCulture), date[10..]);
            candidate = ParseExact(expanded, "dd-MMM-yyyy HH:mm:ss 'GMT'", 18);
        }

        if (candidate is null)
        {
            return null;
        }

        var weekday = date.Slice(17, 2) is "60"
            ? candidate.Value.AddSeconds(-1)
            : candidate.Value;

        return text[..comma]
            .SequenceEqual(weekday.ToString("dddd", CultureInfo.InvariantCulture))
            ? candidate
            : null;
    }

    private static DateTimeOffset? ParseExact(
        ReadOnlySpan<char> text,
        string format,
        int secondsIndex
    )
    {
        // WHY: DateTimeOffset has no portable leap-second representation. Compare 23:59:60
        // with the next representable second after checking the original date and weekday.
        var leap = text.Length >= secondsIndex + 2 && text.Slice(secondsIndex, 2) is "60";

        if (leap)
        {
            if (text.Slice(secondsIndex - 6, 6) is not "23:59:")
            {
                return null;
            }

            text = string.Concat(text[..secondsIndex], "59", text[(secondsIndex + 2)..]);
        }

        if (!DateTimeOffset.TryParseExact(text, format, CultureInfo.InvariantCulture, Utc, out var parsed)
            || !text.SequenceEqual(parsed.ToString(format, CultureInfo.InvariantCulture)))
        {
            return null;
        }

        return leap && parsed < DateTimeOffset.MaxValue.AddSeconds(-1)
            ? parsed.AddSeconds(1)
            : parsed;
    }
}
