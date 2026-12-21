namespace Doka.Scim.Protocol.Filters;

internal readonly record struct ScimTemporalComparison
{
    private const int FourteenHours = 14 * 60 * 60;

    private static readonly BigInteger s_epoch = new ScimTemporalComparison("0001-01-01T00:00:00Z")._seconds;
    private readonly string _fraction;
    private readonly bool _hasTimeZone;
    private readonly BigInteger _seconds;

    internal ScimTemporalComparison(
        string lexical
    )
    {
        var input = lexical.AsSpan();
        var split = input.IndexOf('T');
        var date = input[..split];
        var time = input[(split + 1)..];
        var year = BigInteger.Parse(date[..^6], CultureInfo.InvariantCulture);
        var month = Digits(date[^5..^3]);
        var day = Digits(date[^2..]);
        var hour = Digits(time[..2]);
        var minute = Digits(time[3..5]);
        var second = Digits(time[6..8]);
        var zone = time.IndexOfAny('Z', '+', '-');
        _hasTimeZone = zone >= 0;
        var offset = 0;
        if (_hasTimeZone && time[zone] != 'Z')
        {
            offset = (Digits(time.Slice(zone + 1, 2)) * 60 + Digits(time.Slice(zone + 4, 2))) * 60;
            offset = time[zone] == '+'
                ? offset
                : -offset;
        }

        var end = _hasTimeZone
            ? zone
            : time.Length;

        _fraction = end > 8
            ? time[9..end]
                .TrimEnd('0')
                .ToString()
            : string.Empty;

        // WHY: Gregorian eras start in March so that leap days fall at the end of each cycle.
        var adjustedYear = month <= 2
            ? year - 1
            : year;

        var era = BigInteger.DivRem(adjustedYear, 400, out var withinEra);
        if (withinEra.Sign < 0)
        {
            era--;
            withinEra += 400;
        }

        var dayOfYear = (153
                * (month
                    + (month > 2
                        ? -3
                        : 9))
                + 2)
            / 5
            + day
            - 1;

        var days = era * 146097 + withinEra * 365 + withinEra / 4 - withinEra / 100 + dayOfYear;
        _seconds = days * 86400 + hour * 3600 + minute * 60 + second - offset;
    }

    private ScimTemporalComparison(
        BigInteger seconds,
        string fraction
    )
    {
        _seconds = seconds;
        _fraction = fraction;
        _hasTimeZone = true;
    }

    internal static ScimTemporalComparison FromUtcTicks(
        long ticks
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ticks, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ticks, DateTime.MaxValue.Ticks);
        var seconds = Math.DivRem(ticks, TimeSpan.TicksPerSecond, out var fraction);

        return new ScimTemporalComparison(
            s_epoch + seconds,
            fraction
                .ToString("D7", CultureInfo.InvariantCulture)
                .TrimEnd('0'));
    }

    internal int? CompareTo(
        ScimTemporalComparison other
    )
    {
        if (_hasTimeZone == other._hasTimeZone)
        {
            return ComparePoint(_seconds, other._seconds, other);
        }

        var difference = _seconds - other._seconds;
        var latest = ComparePoint(difference + FourteenHours, 0, other);
        if (latest < 0)
        {
            return -1;
        }

        var earliest = ComparePoint(difference - FourteenHours, 0, other);

        return earliest > 0
            ? 1
            : null;
    }

    private int ComparePoint(
        BigInteger left,
        BigInteger right,
        ScimTemporalComparison other
    )
    {
        var difference = left.CompareTo(right);

        return difference != 0
            ? difference
            : string.CompareOrdinal(_fraction, other._fraction);
    }

    private static int Digits(
        ReadOnlySpan<char> digits
    ) => (digits[0] - '0') * 10 + digits[1] - '0';
}
