namespace Doka.Scim.Protocol.Async;

internal sealed partial class ScimAsyncExecutor
{
    /// <summary>
    ///     Marks as failed every open Bulk part before the given position, and every open one of the given members,
    ///     that no grant lets the worker complete. A part that only waits for its turn stays open. Returns the
    ///     transactions of the marked parts as well.
    /// </summary>
    /// <remarks>
    ///     WHY: RFC 7644 section 3.7 requires as many changes as possible despite partial failures, so such a part
    ///     must not hold the others once its retry lifetime ended. It keeps its own pending state, because the
    ///     missing grant carries the signing key of its completion event.
    ///     https://www.rfc-editor.org/rfc/rfc7644#section-3.7
    /// </remarks>
    private async Task<(IReadOnlyList<ScimAsyncBatchEntry> Entries, string[] Passed)> PassUnavailableAsync(
        ScimProvisioningScope scope,
        IReadOnlyList<ScimAsyncBatchEntry> entries,
        int before,
        int[] members,
        CancellationToken cancellationToken
    )
    {
        var marked = entries
            .OrderBy(entry => entry.Slot.ExecutionOrder)
            .ToArray();

        List<string> passed = [];
        for (var i = 0; i < marked.Length; i++)
        {
            var entry = marked[i];
            var member = members.Contains(entry.Slot.OriginalIndex);
            if (entry.Failed is not null
                || (entry.Slot.ExecutionOrder >= before && !member))
            {
                continue;
            }

            if (await IsUnavailableAsync(scope, entry.Slot, cancellationToken)
                .ConfigureAwait(false))
            {
                marked[i] = entry with { Failed = true };
                passed.Add(ScimSecurityEvents.BulkTransaction(entry.Slot.Directory, entry.Slot.OriginalIndex));
            }
            else if (!member)
            {
                // WHY: The others wait for this part in any case, so the parts behind it need no look.
                break;
            }
        }

        return (marked, passed.ToArray());
    }

    /// <summary>Tells whether the host supplies no grant that binds to the pending part.</summary>
    private async Task<bool> IsUnavailableAsync(
        ScimProvisioningScope scope,
        ScimAsyncBatchSlot slot,
        CancellationToken cancellationToken
    )
    {
        // WHY: The host answers for another part here. Whatever its answer does to the scope must not reach the part
        // that asks.
        await using var probe = _factory.CreateAsyncScope();
        var record = await probe
            .ServiceProvider
            .GetRequiredService<IScimAsyncStore>()
            .FindAsync(ScimSecurityEvents.BulkTransaction(slot.Directory, slot.OriginalIndex), scope, cancellationToken)
            .ConfigureAwait(false);

        if (record is null
            || record.Completed.HasValue)
        {
            return false;
        }

        try
        {
            var data = ReadRequest(probe.ServiceProvider, record.Intent);
            CryptographicOperations.ZeroMemory(data.Body);

            return await RestoreAsync(probe.ServiceProvider, record, data, null, cancellationToken)
                .ConfigureAwait(false) is null;
        }
        catch when (!cancellationToken.IsCancellationRequested)
        {
            // WHY: A host may throw where another returns null. Such a part cannot record a result either, because its
            // completion needs the same grant, so it must not end the part that asks. Its own attempt logs the failure.
            return true;
        }
    }

    private sealed partial class Execution
    {
        /// <summary>Rejects a part that a later part of the Bulk request was decided without.</summary>
        private void RequireNoLaterDecision(
            IReadOnlyList<ScimAsyncBatchEntry> entries,
            ScimAsyncBatchSlot slot
        )
        {
            if (IsDecidedLater(entries, slot))
            {
                throw LaterDecision();
            }
        }

        /// <summary>
        ///     Tells whether a later part of the Bulk request has already written or was refused with a status that can
        ///     rest on this one.
        /// </summary>
        /// <remarks>
        ///     WHY: Only a part that had no grant beyond its retry lifetime is passed. Its write would now take effect
        ///     after the later ones and could overwrite them, or would contradict the failure the client read for the
        ///     parts behind it. The status does not tell whether HTTP 400 rests on this part, so each one counts. Any
        ///     other failure of a later part, for example a missing permission, changed nothing and depends on nothing.
        /// </remarks>
        private bool IsDecidedLater(
            IReadOnlyList<ScimAsyncBatchEntry> entries,
            ScimAsyncBatchSlot slot
        )
        {
            var members = Data.Part?.Cycle ?? [];

            return entries.Any(entry => entry.Slot.ExecutionOrder > slot.ExecutionOrder
                && !members.Contains(entry.Slot.OriginalIndex)
                && entry is { Failed: false }
                    or
                    {
                        Failed: true,
                        Status: null or ScimHttpStatusCodes.BadRequest or ScimHttpStatusCodes.FailedDependency,
                    });
        }

        private static ScimProtocolException LaterDecision() => new(
            ScimHttpStatusCodes.Conflict,
            null,
            "Later operations of the Bulk request were already completed without this one.");

        /// <summary>Repeats the check of the order inside the transaction that commits the write.</summary>
        /// <remarks>
        ///     WHY: The clock of this host does not tell whether another host has given this part up, so every part
        ///     looks at the stored state of the others. Each writer has stored its own completion before it reads the
        ///     others under lock, so of two parts that commit at the same time at least one sees the other or is rolled
        ///     back.
        /// </remarks>
        private async Task RequireOrderAtCommitAsync(
            CancellationToken cancellationToken
        )
        {
            if (_intent.BatchSlot is not { } slot)
            {
                return;
            }

            var entries = await _store
                .DirectoryAsync(slot.Directory, _intent.Scope, cancellationToken)
                .ConfigureAwait(false);

            RequireNoLaterDecision(entries, slot);
        }

        /// <summary>
        ///     Gets the failure to record: the given one, or the conflict when the given one invites a repetition and a
        ///     later part was decided without this one.
        /// </summary>
        /// <remarks>
        ///     WHY: An engine can end the write that lost against a later part with a serialization failure before the
        ///     order is checked. The repetition such a failure invites could only end with the conflict.
        /// </remarks>
        private async Task<ScimProtocolException> FinalErrorAsync(
            ScimProtocolException error,
            CancellationToken cancellationToken
        )
        {
            if (IsFinal(error)
                || _intent.BatchSlot is not { } slot)
            {
                return error;
            }

            var entries = await _store
                .DirectoryAsync(slot.Directory, _intent.Scope, cancellationToken)
                .ConfigureAwait(false);

            return IsDecidedLater(entries, slot)
                ? LaterDecision()
                : error;
        }
    }
}
