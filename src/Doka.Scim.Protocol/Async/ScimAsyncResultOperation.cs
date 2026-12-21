namespace Doka.Scim.Protocol.Async;

/// <summary>Serves one retrieval of an asynchronous result without depending on a transport.</summary>
internal static class ScimAsyncResultOperation
{
    /// <summary>
    ///     Selects the completion or the Bulk directory the request addresses for its caller and evaluates the
    ///     request conditions against it.
    /// </summary>
    internal static async Task<ScimAsyncResultOutcome> ExecuteAsync(
        ScimOperationContext context,
        ScimAsyncResultRequest request,
        CancellationToken cancellationToken
    )
    {
        // WHY: A host that maps the result routes on their own without asynchronous execution has no result to
        // serve, so the routes answer like an unknown result instead of failing on the missing services.
        if (context.Services.GetService<ScimAsyncOptions>() is not { } options
            || context.Services.GetService<IScimAsyncAuthority>() is not { } authority)
        {
            throw ScimAsyncRequests.Missing();
        }

        var scope = await authority
                .IdentifyAsync(context.Caller, cancellationToken)
                .ConfigureAwait(false)
            ?? throw ScimAsyncRequests.Missing();

        ScimAccessEvidence.Bind(context, scope);
        if (request.Method is not (ScimHttpMethods.Get or ScimHttpMethods.Head))
        {
            return new ScimAsyncResultOutcome
            {
                Answer = ScimAsyncResultAnswer.Method,
                Allow = "GET, HEAD, OPTIONS",
            };
        }

        var txn = request.Transaction;
        if (!Guid.TryParseExact(txn, "N", out _)
            || txn.Any(char.IsAsciiLetterUpper))
        {
            throw ScimAsyncRequests.Missing();
        }

        var store = context.Services.GetRequiredService<IScimAsyncStore>();
        if (request.Index is { } index)
        {
            if (!int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number.ToString(CultureInfo.InvariantCulture) != index)
            {
                throw ScimAsyncRequests.Missing();
            }

            txn = ScimSecurityEvents.BulkTransaction(txn, number);
        }

        var result = await ScimAsyncRequests
            .ReadResultAsync(
                context,
                request.Admission(),
                budgetCancellationToken => SelectResultAsync(
                    context,
                    request,
                    store,
                    authority,
                    scope,
                    txn,
                    request.Index is null,
                    options,
                    budgetCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.Pending is { } pending)
        {
            return new ScimAsyncResultOutcome
            {
                Answer = ScimAsyncResultAnswer.Pending,
                Transaction = pending,
            };
        }

        return Conditional(
            context,
            request,
            result.Selected ?? throw new InvalidOperationException("A completed result selects a representation."),
            result.Modified);
    }

    private static async Task<(ScimSelectedRepresentation? Selected, DateTimeOffset? Modified, string? Pending)>
        SelectResultAsync(
            ScimOperationContext context,
            ScimAsyncResultRequest request,
            IScimAsyncStore store,
            IScimAsyncAuthority authority,
            ScimProvisioningScope scope,
            string txn,
            bool allowDirectory,
            ScimAsyncOptions options,
            CancellationToken cancellationToken
        )
    {
        var record = await store
            .FindResultAsync(txn, scope, cancellationToken)
            .ConfigureAwait(false);

        if (record is null && allowDirectory)
        {
            return (await SelectDirectoryAsync(context, store, authority, scope, txn, cancellationToken)
                .ConfigureAwait(false), null, null);
        }

        if (record is null)
        {
            throw ScimAsyncRequests.Missing();
        }

        var intent = record.Intent;
        var grant = await authority
            .ResolveAsync(context.Caller, intent.ResourceType, intent.Method, intent.SubjectId, true, cancellationToken)
            .ConfigureAwait(false);

        if (grant is null
            || !ScimAsyncRequests.Matches(grant, scope, grant.ResourceType)
            || grant.ResourceType.Name != intent.ResourceType)
        {
            throw ScimAsyncRequests.Missing();
        }

        if (record.Completed is null
            || record.Removed)
        {
            await ScimAsyncRequests
                .VerifyResultReleaseAsync(
                    authority,
                    context.Caller,
                    record,
                    grant,
                    null,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            if (record.Removed)
            {
                throw ScimAsyncRequests.Removed(options);
            }

            if (options.ConcealPending)
            {
                throw ScimAsyncRequests.Missing();
            }

            return (null, null, intent.TransactionId);
        }

        var result = ScimAsyncRequests.OpenResult(context.Services, record, grant);
        var representation = ScimSelectedRepresentation.FromBytes(
            "application/secevent+jwt",
            Encoding.ASCII.GetBytes(result.Token));

        await ScimAsyncRequests
            .VerifyResultReleaseAsync(
                authority,
                context.Caller,
                record,
                grant,
                (context.Services, request.TransportQualifiedAsync),
                result,
                cancellationToken)
            .ConfigureAwait(false);

        ScimAsyncRequests.RequireLiveResult(context.Services, record.Completed);

        return (representation, record.Completed, null);
    }

    private static async Task<ScimSelectedRepresentation> SelectDirectoryAsync(
        ScimOperationContext context,
        IScimAsyncStore store,
        IScimAsyncAuthority authority,
        ScimProvisioningScope scope,
        string txn,
        CancellationToken cancellationToken
    )
    {
        var entries = await store
            .DirectoryAsync(txn, scope, cancellationToken)
            .ConfigureAwait(false);

        if (entries.Count == 0
            || !await authority
                .CanNavigateDirectoryAsync(context.Caller, scope, txn, cancellationToken)
                .ConfigureAwait(false))
        {
            throw ScimAsyncRequests.Missing();
        }

        List<ScimAsyncBatchEntry> visible = [];

        // WHY: Index access avoids the enumerator behind the list interface.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (await CanNavigateAsync(context, authority, scope, entry, cancellationToken)
                .ConfigureAwait(false))
            {
                visible.Add(entry);
            }
        }

        var released = new List<int>(visible.Count);

        // WHY: The indexable collection is walked by index; the body leaves it unchanged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < visible.Count; i++)
        {
            var entry = visible[i];
            if (await CanNavigateAsync(context, authority, scope, entry, cancellationToken)
                .ConfigureAwait(false))
            {
                released.Add(entry.Slot.OriginalIndex);
            }
        }

        await RequireCurrentOwnerAsync(context, authority, scope, txn, cancellationToken)
            .ConfigureAwait(false);

        var directory = new Uri(entries[0].Slot.DirectoryUri, UriKind.Absolute);
        var document = ScimCompletionDirectory.Write(directory, txn, released);

        return ScimSelectedRepresentation.FromBytes(
            "application/linkset+json; profile=\"" + ScimCompletionDirectory.Profile + "\"",
            JsonSerializer.SerializeToUtf8Bytes(document));
    }

    private static async Task<bool> CanNavigateAsync(
        ScimOperationContext context,
        IScimAsyncAuthority authority,
        ScimProvisioningScope scope,
        ScimAsyncBatchEntry entry,
        CancellationToken cancellationToken
    )
    {
        if (!await authority
            .CanNavigateChildAsync(context.Caller, scope, entry, cancellationToken)
            .ConfigureAwait(false))
        {
            return false;
        }

        var grant = await authority
            .ResolveAsync(context.Caller, entry.ResourceType, entry.Method, entry.SubjectId, true, cancellationToken)
            .ConfigureAwait(false);

        if (grant is null
            || grant.ResourceType.Name != entry.ResourceType
            || !ScimAsyncRequests.Matches(grant, scope, grant.ResourceType))
        {
            return false;
        }

        return entry.CollectionKey == ScimScopedKey.ForCollection(grant.ResourceType);
    }

    private static async Task RequireCurrentOwnerAsync(
        ScimOperationContext context,
        IScimAsyncAuthority authority,
        ScimProvisioningScope scope,
        string txn,
        CancellationToken cancellationToken
    )
    {
        var currentOwner = await authority
            .IdentifyAsync(context.Caller, cancellationToken)
            .ConfigureAwait(false);

        if (currentOwner is null
            || currentOwner.TenantId != scope.TenantId
            || currentOwner.SourceId != scope.SourceId
            || currentOwner.ActorId != scope.ActorId
            || !await authority
                .CanNavigateDirectoryAsync(context.Caller, currentOwner, txn, cancellationToken)
                .ConfigureAwait(false))
        {
            throw ScimAsyncRequests.Missing();
        }
    }

    /// <summary>Evaluates the request conditions against the selected representation.</summary>
    private static ScimAsyncResultOutcome Conditional(
        ScimOperationContext context,
        ScimAsyncResultRequest request,
        ScimSelectedRepresentation selected,
        DateTimeOffset? modified
    )
    {
        var status = ScimHttpPreconditions
            .Parse(request.Conditions, context.Services.GetService<TimeProvider>() ?? TimeProvider.System)
            .Evaluate(request.Method, true, selected.EntityTag, modified);

        if (status.HasValue
            && status != ScimHttpStatusCodes.NotModified)
        {
            throw new ScimProtocolException(status.Value, null, "A request precondition was not met.");
        }

        return new ScimAsyncResultOutcome
        {
            Answer = ScimAsyncResultAnswer.Selected,
            Status = status ?? ScimHttpStatusCodes.Ok,
            Representation = selected,
            Modified = modified,
        };
    }
}
