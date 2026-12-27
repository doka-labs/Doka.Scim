namespace Doka.Scim.Protocol.Async;

internal sealed partial class ScimAsyncExecutor
{
    private async Task ProcessAsync(
        IServiceProvider services,
        ScimAsyncRecord record,
        CancellationToken cancellationToken
    )
    {
        var data = ReadRequest(services, record.Intent);
        try
        {
            if (data.Part?.Cycle is not { Length: > 0 } members)
            {
                await ProcessOneAsync(services, record, data, null, cancellationToken)
                    .ConfigureAwait(false);

                return;
            }

            await ProcessCycleAsync(services, record, data, members, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data.Body);
        }
    }

    /// <summary>
    ///     Creates the mutually dependent resources of a Bulk component together once this part is the first open
    ///     one, and gives every part its own protected failure when they cannot be created together.
    /// </summary>
    private async Task ProcessCycleAsync(
        IServiceProvider services,
        ScimAsyncRecord record,
        ScimAsyncData data,
        int[] members,
        CancellationToken cancellationToken
    )
    {
        var intent = record.Intent;
        var slot = intent.BatchSlot ?? throw new InvalidOperationException("Missing Bulk directory binding.");
        var store = services.GetRequiredService<IScimAsyncStore>();
        var entries = await store
            .DirectoryAsync(slot.Directory, intent.Scope, cancellationToken)
            .ConfigureAwait(false);

        var component = ReadComponent(entries, members, slot);
        string[] passed = [];
        if (IsExpired(record.Accepted))
        {
            (entries, passed) = await PassUnavailableAsync(
                    intent.Scope,
                    entries,
                    component[0].Slot.ExecutionOrder,
                    members,
                    cancellationToken)
                .ConfigureAwait(false);

            component = ReadComponent(entries, members, slot);
        }

        // WHY: A picked part without a grant waits for the host and not for its turn, so its waits keep growing.
        if (component.Any(entry => entry.Slot.OriginalIndex == slot.OriginalIndex && entry.Failed is not null))
        {
            return;
        }

        var first = component.FirstOrDefault(entry => entry.Failed is null);
        if (first?.Slot.OriginalIndex != slot.OriginalIndex
            || entries.Any(entry
                => entry.Slot.ExecutionOrder < component[0].Slot.ExecutionOrder && entry.Failed is null))
        {
            AwaitEarlierPart(intent);

            return;
        }

        var stages = await PrepareStagesAsync(
                services,
                record,
                data,
                (members, slot, entries, passed),
                component,
                cancellationToken)
            .ConfigureAwait(false);

        if (stages is null)
        {
            return;
        }

        var otherFailure = new ScimProtocolException(
            ScimHttpStatusCodes.Conflict,
            null,
            "The mutually dependent resources could not be created together.");

        if (stages.All(stage => stage.Create is not null)
            && stages.Count == component.Length
            && store is IScimAsyncCycleStore cycles
            && await TryCommitCycleAsync(services, cycles, stages, record.Accepted, cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            var reject = stage.Reject
                ?? throw new InvalidOperationException("A prepared cycle part carries its rejection.");

            // WHY: Another attempt decides the component when this one is no longer current for a part of it.
            if (!await reject(stage.Error ?? otherFailure, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }
        }
    }

    private static ScimAsyncBatchEntry[] ReadComponent(
        IReadOnlyList<ScimAsyncBatchEntry> entries,
        int[] members,
        ScimAsyncBatchSlot slot
    )
    {
        var indices = members.ToHashSet();
        var component = entries
            .Where(entry => indices.Contains(entry.Slot.OriginalIndex))
            .OrderBy(entry => entry.Slot.ExecutionOrder)
            .ToArray();

        if (component.Length != indices.Count
            || members.Length != indices.Count
            || !indices.Contains(slot.OriginalIndex)
            || component.Any(entry => entry.Method != ScimHttpMethods.Post))
        {
            throw new InvalidOperationException("Invalid protected Bulk dependency component.");
        }

        return component;
    }

    /// <summary>
    ///     Prepares the creation of every open part of the component. Returns null when a part is gone, already
    ///     complete, or not ready to join the cycle.
    /// </summary>
    private async Task<List<CyclePart>?> PrepareStagesAsync(
        IServiceProvider services,
        ScimAsyncRecord record,
        ScimAsyncData data,
        (int[] Members, ScimAsyncBatchSlot Slot, IReadOnlyList<ScimAsyncBatchEntry> Entries, string[] Passed) directory,
        ScimAsyncBatchEntry[] component,
        CancellationToken cancellationToken
    )
    {
        var intent = record.Intent;
        var (members, slot, entries, passed) = directory;
        var store = services.GetRequiredService<IScimAsyncStore>();
        var stages = new List<CyclePart>(component.Length);
        foreach (var member in component.Where(entry => entry.Failed is null))
        {
            var child = member.Slot == slot
                ? record
                : await store
                    .FindAsync(
                        ScimSecurityEvents.BulkTransaction(slot.Directory, member.Slot.OriginalIndex),
                        intent.Scope,
                        cancellationToken)
                    .ConfigureAwait(false);

            if (child is null
                || child.Completed.HasValue)
            {
                return null;
            }

            if (member.Slot != slot)
            {
                Track(child);
            }

            var content = member.Slot == slot
                ? data
                : ReadRequest(services, child.Intent);

            try
            {
                if (child.Intent.BatchSlot != member.Slot
                    || child.Intent.SubjectId != member.SubjectId
                    || child.Intent.Method != ScimHttpMethods.Post
                    || content.Part?.Cycle is not { } cycle
                    || !cycle.SequenceEqual(members))
                {
                    throw new InvalidOperationException("Inconsistent protected Bulk dependency component.");
                }

                var stage = new CyclePart(entries, passed, component[0].Slot.ExecutionOrder);
                await ProcessOneAsync(services, child, content, stage, cancellationToken)
                    .ConfigureAwait(false);

                if (stage.Reject is null)
                {
                    return null;
                }

                stages.Add(stage);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(content.Body);
            }
        }

        return stages;
    }

    /// <summary>
    ///     Claims and commits every prepared creation in one store transaction. Returns false when the transaction
    ///     rolled back with an error that ends the operations, which leaves each part to its own failure.
    /// </summary>
    private async Task<bool> TryCommitCycleAsync(
        IServiceProvider services,
        IScimAsyncCycleStore cycles,
        List<CyclePart> stages,
        DateTimeOffset accepted,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var creates = stages
                .Select(stage => stage.Create
                    ?? throw new InvalidOperationException("A committed cycle part carries its creation."))
                .ToArray();

            if (!await ClaimAsync(
                    services,
                    creates
                        .Select(create => create.Intent)
                        .ToArray(),
                    cancellationToken)
                .ConfigureAwait(false))
            {
                return true;
            }

            await ScimOperationBudget
                .WriteAsync(
                    services,
                    async budgetCancellationToken =>
                    {
                        await cycles
                            .ExecuteCycleAsync(creates, budgetCancellationToken)
                            .ConfigureAwait(false);

                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            foreach (var create in creates)
            {
                Settle(create.Intent);
            }

            return true;
        }
        catch (ScimBulkCycleException error) when (Ends(error, accepted))
        {
            stages[error.Index].Error = error;
        }
        catch (ScimProtocolException error) when (Ends(error, accepted))
        {
            // WHY: The transaction rolled back. Each original subject receives its own protected failure.
        }

        return false;
    }

    private static ScimAsyncData ReadRequest(
        IServiceProvider services,
        ScimAsyncIntent intent
    )
    {
        var plain = ScimAsyncRequests
            .Protector(services, intent.Scope, intent.TransactionId, "request")
            .Unprotect(intent.ProtectedRequest);

        try
        {
            return JsonSerializer.Deserialize<ScimAsyncData>(plain)
                ?? throw new InvalidOperationException("Missing asynchronous request.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private sealed class CyclePart
    {
        public CyclePart(
            IReadOnlyList<ScimAsyncBatchEntry> entries,
            string[] passed,
            int firstExecutionOrder
        )
        {
            Entries = entries;
            Passed = passed;
            FirstExecutionOrder = firstExecutionOrder;
        }

        internal IReadOnlyList<ScimAsyncBatchEntry> Entries { get; }
        internal string[] Passed { get; }
        internal int FirstExecutionOrder { get; }
        internal ScimAsyncCycleCreate? Create { get; set; }
        internal ScimProtocolException? Error { get; set; }
        internal Func<ScimProtocolException, CancellationToken, Task<bool>>? Reject { get; set; }
    }
}
