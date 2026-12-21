namespace Doka.Scim.Protocol.Events;

internal static class ScimSetRejectionReader
{
    private static readonly string[] s_categories =
    [
        ScimSetErrorCodes.InvalidRequest, ScimSetErrorCodes.InvalidKey, ScimSetErrorCodes.InvalidIssuer,
        ScimSetErrorCodes.InvalidAudience, ScimSetErrorCodes.AuthenticationFailed,
        ScimSetErrorCodes.AccessDenied,
    ];

    internal static async Task<ScimSetRejectionException?> ReadAsync(
        HttpContent content,
        int maximumBytes,
        CancellationToken cancellationToken
    )
    {
        if (!string.Equals(
            content.Headers.ContentType?.MediaType,
            "application/json",
            StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            await content
                .LoadIntoBufferAsync(maximumBytes, cancellationToken)
                .ConfigureAwait(false);

            var bytes = await content
                .ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false);

            using var document = ScimJsonInput.Read(bytes, 64);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(ScimSetDeliveryMembers.Description, out var description)
                || description.ValueKind != JsonValueKind.String
                || !root.TryGetProperty(ScimSetDeliveryMembers.Error, out var code)
                || code.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            foreach (var category in s_categories)
            {
                if (code.ValueEquals(category))
                {
                    return new ScimSetRejectionException(category);
                }
            }

            return null;
        }
        catch (Exception error) when (error is ScimProtocolException or HttpRequestException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }
}
