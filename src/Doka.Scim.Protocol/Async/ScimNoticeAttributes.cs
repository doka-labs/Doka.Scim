namespace Doka.Scim.Protocol.Async;

internal static class ScimNoticeAttributes
{
    private static readonly ScimFilterLimits s_limits = new();

    internal static bool Valid(
        JsonElement attributes,
        ScimSetEventPolicy? policy
    ) => attributes.ValueKind == JsonValueKind.Array
        && attributes
            .EnumerateArray()
            .All(item => item.ValueKind == JsonValueKind.String
                && item.GetString() is { Length: > 0 } path
                && (ScimPatchPathResolver.IsValidPath(path, policy?.PatchPathLimits ?? s_limits)
                    || (policy is not null
                        && policy.AdditionalNoticeNames.Contains(path, StringComparer.Ordinal)
                        && ScimFilterParser.CheckTextBudget(path, policy.PatchPathLimits) == ScimFilterError.None)));
}
