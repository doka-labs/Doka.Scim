namespace Doka.Scim.Protocol.Async;

internal static partial class ScimAsyncBulkRequests
{
    private sealed partial class Acceptance
    {
        /// <summary>
        ///     Reads the complete Bulk response once every part has completed, under current grants that still match
        ///     the historical ones. Returns null while a part is open or when a result carries credentials.
        /// </summary>
        private async Task<JsonObject?> ReadCompletedAsync(
            CancellationToken cancellationToken
        )
        {
            var entries = await _store
                .DirectoryAsync(_txn, Requests[0].Scope, cancellationToken)
                .ConfigureAwait(false);

            if (entries.Count != _plan.Count
                || entries.Any(entry => !entry.Failed.HasValue))
            {
                return null;
            }

            var services = _context.Services;
            var include = services.GetService<ScimBulkOptions>()
                    ?.IncludeSuccessResponses
                ?? true;

            var rows = new JsonArray();
            var grants = new List<(string Method, string Subject, ScimAsyncGrant Grant)>(_plan.Count);

            var earliest = DateTimeOffset.MaxValue;
            foreach (var part in _plan.OrderBy(item => item.OriginalIndex))
            {
                var cmd = part.Command;
                var id = ScimSecurityEvents.BulkTransaction(_txn, part.OriginalIndex);
                var record = await _store
                        .FindResultAsync(id, Requests[0].Scope, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw ScimAsyncRequests.Missing();

                var grant = await _authority
                    .ResolveAsync(
                        _context.Caller,
                        cmd.ResourceType.Name,
                        cmd.Method,
                        part.SubjectId,
                        true,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (grant is null)
                {
                    throw ScimAsyncRequests.Missing();
                }

                var result = ScimAsyncRequests.OpenResult(services, record, grant);
                if (ScimAsyncRequests.CarriesCredentials(cmd.ResourceType, result))
                {
                    _requiresProtectedResult = true;

                    return null;
                }

                if (record.Completed is { } completed
                    && completed < earliest)
                {
                    earliest = completed;
                }

                grants.Add((cmd.Method, part.SubjectId, grant));
                rows.Add(Row(part, result, include));
            }

            // WHY: The indexable collection is walked by index; the body leaves it unchanged.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < grants.Count; i++)
            {
                var (method, subject, expected) = grants[i];
                var current = await _authority
                    .ResolveAsync(_context.Caller, expected.ResourceType.Name, method, subject, true, cancellationToken)
                    .ConfigureAwait(false);

                if (!ScimAsyncRequests.MatchesHistoricalGrant(expected, current))
                {
                    throw ScimAsyncRequests.Missing();
                }
            }

            await ReauthorizeAliasesAsync(cancellationToken)
                .ConfigureAwait(false);

            ScimAsyncRequests.RequireLiveResult(services, earliest);

            return new JsonObject
            {
                [ScimAttributeNames.Schemas] = new JsonArray(ScimMessageUris.BulkResponse),
                [ScimMessageMembers.Operations] = rows,
            };
        }

        private static JsonObject Row(
            ScimAsyncBulkPart part,
            ScimAsyncResult result,
            bool include
        )
        {
            var cmd = part.Command;
            var failed = result.Status >= ScimHttpStatusCodes.BadRequest;

            return ScimBulkExecutor.CreateResult(
                cmd.Method,
                part.BulkId,
                result.Status,
                failed && cmd.Method == ScimHttpMethods.Post
                    ? null
                    : result.Location,
                result.Version,
                failed || include
                    ? result.Resource
                    : null);
        }
    }
}
