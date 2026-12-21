namespace Doka.AspNetCore.Scim.Search;

internal static class ScimSearchTarget
{
    internal static IEnumerable<KeyValuePair<string, string>> Parameters(
        QueryString query
    )
    {
        foreach (var pair in new QueryStringEnumerable(query.Value))
        {
            yield return KeyValuePair.Create(
                pair
                    .DecodeName()
                    .ToString(),
                pair
                    .DecodeValue()
                    .ToString());
        }
    }

    internal static int CursorBudget(
        HttpRequest request,
        int maximumRequestTargetBytes,
        int maximumCursorBytes
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRequestTargetBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumCursorBytes);
        var raw = request.HttpContext.Features.Get<IHttpRequestFeature>()
                ?.RawTarget
            ?? request.PathBase.ToUriComponent() + request.Path.ToUriComponent() + request.QueryString.ToUriComponent();

        var length = Encoding.UTF8.GetByteCount(raw);
        if (length > maximumRequestTargetBytes)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.UriTooLong,
                null,
                "The request target exceeds the configured limit.");
        }

        var marker = raw.IndexOf('?', StringComparison.Ordinal);
        var available = maximumRequestTargetBytes - length;
        var occurrences = 0;
        if (marker >= 0)
        {
            foreach (var segment in raw
                .AsSpan(marker + 1)
                .Split('&'))
            {
                var field = raw
                    .AsSpan(marker + 1)[segment];

                var equals = field.IndexOf('=');
                var name = equals < 0
                    ? field
                    : field[..equals];

                if (!string.Equals(
                    Uri.UnescapeDataString(name.ToString()),
                    ScimMessageMembers.Cursor,
                    StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                occurrences++;
                available += equals < 0
                    ? -1
                    : Encoding.UTF8.GetByteCount(field[(equals + 1)..]);
            }
        }

        if (occurrences == 0
            && request.Method == ScimHttpMethods.Post)
        {
            return maximumCursorBytes;
        }

        available = occurrences switch
        {
            > 0 => available / occurrences,
            _ when raw.EndsWith('?') => available - 7,
            _ => available - 8,
        };

        // WHY: A positive probe lets the issuing path report a controlled error if even a compact reference cannot fit.
        return Math.Clamp(available, 1, maximumCursorBytes);
    }
}
