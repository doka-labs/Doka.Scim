namespace Doka.Scim.Protocol.Async;

internal static class ScimNumericDate
{
    internal static decimal Seconds(
        DateTimeOffset time
    ) => (time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / (decimal)TimeSpan.TicksPerSecond;

    internal static ScimNumericComparison FromSeconds(
        decimal seconds
    ) => new(seconds.ToString(CultureInfo.InvariantCulture));

    internal static void RequireNumber(
        JsonElement value
    )
    {
        if (value.ValueKind != JsonValueKind.Number)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                null,
                "Invalid security event NumericDate.");
        }
    }

    internal static ScimNumericComparison? OptionalBoundary(
        JsonElement claims,
        string name
    )
    {
        if (!claims.TryGetProperty(name, out var value))
        {
            return null;
        }

        RequireNumber(value);

        return new ScimNumericComparison(value.GetRawText());
    }
}
