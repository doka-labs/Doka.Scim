namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimSearchBoundary(
    string? Sort,
    long Bucket,
    bool Missing,
    string Id
)
{
    // WHY: Every order ends with the ID key, so its mark rejects a cursor issued before the text order changed. The
    // mark is no hexadecimal digit.
    private const string CollationMark = "U";

    internal static string IdKey(
        string sort,
        ScimTextOrder order
    ) => order == ScimTextOrder.UnicodeCollation
        ? CollationMark + sort
        : sort;

    internal static ScimSearchBoundary? Parse(
        ScimSearchPosition? after,
        ScimSearchField field,
        bool versionOrder = false,
        ScimTextOrder order = ScimTextOrder.CodePoint
    )
    {
        if (after is null)
        {
            return null;
        }

        static bool Hex(
            string value
        ) => !string.IsNullOrEmpty(value) && value.Length % 2 == 0 && value.All(char.IsAsciiHexDigitUpper);

        var id = after.IdKey;
        if (order == ScimTextOrder.UnicodeCollation)
        {
            id = id.StartsWith(CollationMark, StringComparison.Ordinal)
                ? id[CollationMark.Length..]
                : throw Invalid();
        }

        if (!Hex(id))
        {
            throw Invalid();
        }

        if (after.SortValue is null)
        {
            return new ScimSearchBoundary(null, 0, true, id);
        }

        if (versionOrder)
        {
            return ScimSearchMetadata.IsVersionTag(after.SortValue)
                ? new ScimSearchBoundary(after.SortValue, 0, false, id)
                : throw Invalid();
        }

        if (field is ScimSearchField.Active or ScimSearchField.Created or ScimSearchField.Modified)
        {
            return long.TryParse(after.SortValue, NumberStyles.None, CultureInfo.InvariantCulture, out var tick)
                ? new ScimSearchBoundary(null, tick, false, id)
                : throw Invalid();
        }

        return (after.SortValue.Length == 0 && field == ScimSearchField.Typed) || Hex(after.SortValue)
            ? new ScimSearchBoundary(
                after.SortValue,
                ScimIdentitySearchKeys.Bucket(after.SortValue),
                false,
                id)
            : throw Invalid();
    }

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidCursor,
        "The search continuation position is invalid.");
}
