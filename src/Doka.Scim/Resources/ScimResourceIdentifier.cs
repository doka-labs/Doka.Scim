namespace Doka.Scim;

internal static class ScimResourceIdentifier
{
    internal static bool IsResourceId(
        [NotNullWhen(true)] string? id
    ) => !string.IsNullOrEmpty(id) && !id.Contains("bulkId", StringComparison.Ordinal);

    internal static bool IsAddressable(
        string? id
    )
    {
        if (!IsResourceId(id)
            || string.IsNullOrWhiteSpace(id)
            || id is "." or ".."
            || id.Any(char.IsControl))
        {
            return false;
        }

        for (var remaining = id.AsSpan(); !remaining.IsEmpty;)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out var consumed) != OperationStatus.Done)
            {
                return false;
            }

            remaining = remaining[consumed..];
        }

        return true;
    }
}
