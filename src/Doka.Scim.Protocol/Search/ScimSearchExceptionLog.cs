namespace Doka.Scim.Protocol.Search;

/// <summary>Makes every use of a client-specific search exception traceable without logging request values.</summary>
internal static partial class ScimSearchExceptionLog
{
    [LoggerMessage(
        4017,
        LogLevel.Information,
        "A search used client exceptions of policy revision {PolicyRevision}: merged identical URL parameters "
        + "[{MergedFields}], body values taking precedence over URL values [{BodyFields}].")]
    private static partial void Used(
        ILogger logger,
        string policyRevision,
        string mergedFields,
        string bodyFields
    );

    /// <summary>Records the client exceptions the search used, if any.</summary>
    /// <param name="logger">Creates the logger of the event; called only when the search used an exception.</param>
    /// <param name="policyRevisions">The policy revisions of the granted types.</param>
    /// <param name="request">The read search request.</param>
    internal static void Record(
        Func<ILogger> logger,
        IEnumerable<string> policyRevisions,
        ScimSearchRequest request
    )
    {
        if (request.MergedDuplicateFields.Count == 0
            && request.BodyPrecedenceFields.Count == 0)
        {
            return;
        }

        Used(
            logger(),
            string.Join(
                ',',
                policyRevisions
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)),
            string.Join(',', request.MergedDuplicateFields),
            string.Join(',', request.BodyPrecedenceFields));
    }
}
