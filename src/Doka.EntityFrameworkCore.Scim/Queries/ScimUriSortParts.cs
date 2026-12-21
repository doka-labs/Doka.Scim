namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimUriSortParts(
    string Primary,
    string Secondary,
    string Tertiary,
    string Normalized,
    string Original
)
{
    internal static ScimUriSortParts FromText(
        string text
    )
    {
        var bytes = ScimStringComparison.GetSortKey(text);
        var start = 0;

        string Read(
            int stride
        )
        {
            for (var end = start; end + stride <= bytes.Length; end += stride)
            {
                if (bytes
                        .AsSpan(end, stride)
                        .IndexOfAnyExcept((byte)0)
                    >= 0)
                {
                    continue;
                }

                var value = Convert.ToHexString(bytes.AsSpan(start, end - start));
                start = end + stride;

                return value;
            }

            throw new InvalidOperationException("The collation key lacks its required level separator.");
        }

        return new ScimUriSortParts(Read(2), Read(2), Read(2), Read(3), Convert.ToHexString(bytes.AsSpan(start)));
    }
}
