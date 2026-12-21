namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimSearchBoundary(
    string? Sort,
    long Bucket,
    bool Missing,
    string Id
)
{
    internal static ScimSearchBoundary? Parse(
        ScimSearchPosition? after,
        ScimSearchField field,
        bool versionOrder = false
    )
    {
        if (after is null)
        {
            return null;
        }

        static bool Hex(
            string value
        ) => !string.IsNullOrEmpty(value) && value.Length % 2 == 0 && value.All(char.IsAsciiHexDigitUpper);

        if (!Hex(after.IdKey))
        {
            throw Invalid();
        }

        if (after.SortValue is null)
        {
            return new ScimSearchBoundary(null, 0, true, after.IdKey);
        }

        if (versionOrder)
        {
            return ScimSearchMetadata.IsVersionTag(after.SortValue)
                ? new ScimSearchBoundary(after.SortValue, 0, false, after.IdKey)
                : throw Invalid();
        }

        if (field is ScimSearchField.Active or ScimSearchField.Created or ScimSearchField.Modified)
        {
            return long.TryParse(after.SortValue, NumberStyles.None, CultureInfo.InvariantCulture, out var tick)
                ? new ScimSearchBoundary(null, tick, false, after.IdKey)
                : throw Invalid();
        }

        return (after.SortValue.Length == 0 && field == ScimSearchField.Typed) || Hex(after.SortValue)
            ? new ScimSearchBoundary(
                after.SortValue,
                ScimIdentitySearchKeys.Bucket(after.SortValue),
                false,
                after.IdKey)
            : throw Invalid();
    }

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidCursor,
        "The search continuation position is invalid.");
}
