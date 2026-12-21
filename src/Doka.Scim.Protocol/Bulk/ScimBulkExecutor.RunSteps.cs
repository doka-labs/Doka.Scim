namespace Doka.Scim.Protocol.Bulk;

public static partial class ScimBulkExecutor
{
    private sealed partial class BulkRun
    {
        /// <summary>Executes one ready operation or circular create under its own execution permit.</summary>
        internal async Task ExecuteAsync(
            Work item,
            Work first,
            bool thresholdReached,
            CancellationToken cancellationToken
        )
        {
            IAsyncDisposable? active = null;
            if (!thresholdReached
                && _execution is not null)
            {
                try
                {
                    active = await _execution
                        .EnterAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (ScimProtocolException failure)
                {
                    item.Error = failure;
                }
            }

            await using var permit = active;

            if (item.Component is { } component)
            {
                await ExecuteCycleAsync(item, component, cancellationToken)
                    .ConfigureAwait(false);

                return;
            }

            await ExecuteSingleAsync(item, first, cancellationToken)
                .ConfigureAwait(false);
        }

        private async Task ExecuteCycleAsync(
            Work item,
            Work[] component,
            CancellationToken cancellationToken
        )
        {
            try
            {
                if (item.Error?.Status is ScimHttpStatusCodes.ServiceUnavailable
                    or ScimHttpStatusCodes.FailedDependency)
                {
                    throw item.Error;
                }

                if (_execution is not null)
                {
                    foreach (var member in component)
                    {
                        await _execution
                            .EnsureAccessAsync(member.Command(null, null), cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                if (item.Error is not null)
                {
                    throw item.Error;
                }

                var commands = CycleCommands(item, component);
                if (_execution is not IScimBulkCycleExecution atomic)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Conflict,
                        null,
                        "The resource dispatcher cannot commit these resolved references together.");
                }

                var outcomes = await atomic
                    .ExecuteCycleAsync(commands, cancellationToken)
                    .ConfigureAwait(false);

                CompleteCycle(component, commands, outcomes);
            }
            catch (ScimProtocolException failure)
            {
                FailCycle(component, failure);
            }
        }

        private async Task ExecuteSingleAsync(
            Work item,
            Work first,
            CancellationToken cancellationToken
        )
        {
            var (id, location) = Target(item);
            try
            {
                if (item.Error is { } error)
                {
                    await DiscloseFailureAsync(item, error, id, cancellationToken)
                        .ConfigureAwait(false);
                }

                var command = item.Command(id, item.PreparedReferences.Resolve(Created), item.Entry.Version);
                if (_execution is not null
                    && PairCandidate(item, first) is { } next)
                {
                    var second = next.Command(next.Id, next.PreparedReferences.Resolve(Created), next.Entry.Version);
                    var pair = await _execution
                        .TryExecutePairAsync(command, second, cancellationToken)
                        .ConfigureAwait(false);

                    if (pair is not null)
                    {
                        CompletePair(item, next, pair, location);
                        return;
                    }
                }

                Complete(
                    item,
                    new ScimBulkCompletion(
                        await _dispatch(command, cancellationToken)
                            .ConfigureAwait(false)),
                    location);
            }
            catch (ScimProtocolException failure)
            {
                Complete(item, new ScimBulkCompletion(failure), location);
            }
        }

        /// <summary>Checks access to an identifiable target before its validation failure is reported.</summary>
        /// <exception cref="ScimProtocolException">
        ///     Always: the access failure or else the operation's own error.
        /// </exception>
        private async Task DiscloseFailureAsync(
            Work item,
            ScimProtocolException error,
            string? id,
            CancellationToken cancellationToken
        )
        {
            if (_execution is not null
                && error.Status is not (ScimHttpStatusCodes.ServiceUnavailable or ScimHttpStatusCodes.FailedDependency)
                && item.Type is not null
                && item.Entry.Method is ScimHttpMethods.Post
                    or ScimHttpMethods.Patch
                    or ScimHttpMethods.Put
                    or ScimHttpMethods.Delete
                && (item.Entry.Method == ScimHttpMethods.Post || id is not null))
            {
                await _execution
                    .EnsureAccessAsync(item.Command(id, null), cancellationToken)
                    .ConfigureAwait(false);
            }

            throw error;
        }
    }
}
