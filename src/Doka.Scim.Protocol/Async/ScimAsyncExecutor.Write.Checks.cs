namespace Doka.Scim.Protocol.Async;

internal sealed partial class ScimAsyncExecutor
{
    private sealed partial class Execution
    {
        internal sealed partial class Write
        {
            private bool MayDisclose(
                string schema,
                string attribute
            ) => _channel
                && ScimCompletionCredentialPolicy.Allows(
                    _execution._services,
                    _caller,
                    _execution._grant,
                    _execution._intent,
                    schema,
                    attribute,
                    historical: false);

            private async Task RevalidateAsync(
                ScimResourceSnapshot snapshot,
                CancellationToken cancellationToken
            )
            {
                var execution = _execution;
                var fields = ScimNativeCredentialFields
                    .Present(
                        execution._type,
                        JsonObject.Create(snapshot.Resource)
                        ?? throw new InvalidOperationException("Expected a resource object."))
                    .ToArray();

                if (fields.Length == 0)
                {
                    return;
                }

                var currentCaller = await execution
                    ._authority
                    .RestoreAsync(execution._intent.Scope, cancellationToken)
                    .ConfigureAwait(false);

                var current = currentCaller is null
                    ? null
                    : await execution
                        ._authority
                        .ResolveAsync(
                            currentCaller,
                            execution._type.Name,
                            execution._intent.Method,
                            execution._id,
                            false,
                            cancellationToken)
                        .ConfigureAwait(false);

                if (currentCaller is null
                    || current is null
                    || !ScimAsyncRequests.MatchesHistoricalGrant(execution._grant, current, credentials: true)
                    || fields.Any(field => !ScimCompletionCredentialPolicy.Allows(
                        execution._services,
                        currentCaller,
                        current,
                        execution._intent,
                        field.SchemaId,
                        field.Attribute,
                        historical: false)))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Forbidden,
                        null,
                        "Credential release is unavailable.");
                }
            }

            private async Task ValidateSubjectCommitAsync(
                CancellationToken cancellationToken
            )
            {
                var execution = _execution;
                var currentCaller = await execution
                    ._authority
                    .RestoreAsync(execution._intent.Scope, cancellationToken)
                    .ConfigureAwait(false);

                if (currentCaller is null)
                {
                    throw new InvalidOperationException("The asynchronous collection cannot be reauthorized.");
                }

                var currentGrant = await execution
                    ._authority
                    .ResolveAsync(
                        currentCaller,
                        execution._type.Name,
                        execution._intent.Method,
                        execution._id,
                        false,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (currentGrant is null
                    || !execution.HasExecutionBinding(currentGrant))
                {
                    throw new InvalidOperationException("The asynchronous collection cannot be reauthorized.");
                }

                if (currentGrant.DisclosureRevision != execution.Data.DisclosureRevision)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Forbidden,
                        null,
                        "The original provisioning context is unavailable.");
                }

                var currentAccess = await execution
                    .RestoreAccessAsync(currentCaller, currentGrant, execution.Data, cancellationToken)
                    .ConfigureAwait(false);

                if (currentAccess is null)
                {
                    throw new InvalidOperationException("The asynchronous reference catalog cannot be reauthorized.");
                }

                await execution
                    .RequireOrderAtCommitAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (!execution.BoundSubject)
                {
                    return;
                }

                if (!currentAccess.HasSameReadContext(_access)
                    || currentAccess.CompatibilityProfile != execution.Data.Profile)
                {
                    throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
                }

                await execution
                    .ValidateSubjectAsync(currentCaller, currentAccess, cancellationToken)
                    .ConfigureAwait(false);
            }

            private int? TimedCondition(
                string? tag,
                DateTimeOffset? date
            )
            {
                if (_execution.Data.Part is null)
                {
                    return _conditions.Evaluate(
                        _execution._intent.Method,
                        _targetExists,
                        tag,
                        date,
                        ScimHttpPreconditions.RequiresIfMatch(_access.RequireIfMatch, _execution._intent.Method));
                }

                return _bulk?.MatchesStrong(true, tag) == false
                    ? ScimHttpStatusCodes.PreconditionFailed
                    : null;
            }

            private int? Condition(
                string? tag
            ) => TimedCondition(tag, null);
        }
    }
}
