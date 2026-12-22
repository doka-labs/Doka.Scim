namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimUriSortParts(
    string Primary,
    string Secondary,
    string Tertiary,
    string Normalized,
    string Original
)
{
    /// <summary>Ends the scalar values of a key, in a joined key as in every other one.</summary>
    internal const string Terminator = "00";

    /// <summary>Gets the first part of a joined key, which decides its bucket.</summary>
    internal string Leading(
        ScimTextOrder order
    ) => order == ScimTextOrder.CodePoint
        ? Original
        : Primary;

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

        return new ScimUriSortParts(Read(2), Read(2), Read(2), Read(1), Convert.ToHexString(bytes.AsSpan(start)));
    }
}
