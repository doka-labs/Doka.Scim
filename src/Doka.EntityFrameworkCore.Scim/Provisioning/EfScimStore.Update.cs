namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private async Task<ScimResourceSnapshot> UpdateAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimWriteGuard? guard,
        ScimResourceInput? replacement,
        string operation,
        ImmutableArray<ScimPatchOperation> publicationPatch,
        CancellationToken cancellationToken
    )
    {
        await EnsureIrkTagKeyAsync(scope, type, replacement, publicationPatch, cancellationToken)
            .ConfigureAwait(false);

        var credential = await PrepareUpdatePasswordAsync(
                scope,
                type,
                id,
                guard,
                replacement,
                operation,
                publicationPatch,
                cancellationToken)
            .ConfigureAwait(false);

        string[] appliedRules = [];
        var result = await RunTargetUnitAsync(
                scope,
                type,
                id,
                async (session, unitCancellationToken) =>
                {
                    RequireAsyncUpdateTarget(session, type, id, operation);
                    var staged = await StageUpdateAsync(
                            scope,
                            type,
                            id,
                            guard,
                            replacement,
                            operation,
                            publicationPatch,
                            credential,
                            session,
                            unitCancellationToken)
                        .ConfigureAwait(false);

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    appliedRules = session.AppliedPutRules.ToArray();

                    return staged;
                },
                AccountWriteLocks(scope, type, id),
                IsGroup(type)
                    ? new MembershipWriteLock()
                    : null,
                cancellationToken)
            .ConfigureAwait(false);

        if (appliedRules.Length > 0
            && scope.PutPolicy is { } policy)
        {
            ScimPutRuleLog.Applied(_context, scope, type, id, policy.Generation, appliedRules);
        }

        return result;
    }

    private static void RequireAsyncUpdateTarget(
        ScimCreateSession session,
        ScimResourceTypeDefinition type,
        string id,
        string operation
    )
    {
        var method = operation == "patch"
            ? ScimHttpMethods.Patch
            : ScimHttpMethods.Put;

        if (session.AsyncExecution is { } active
            && (active.Intent.Method != method
                || active.Intent.ResourceType != type.Name
                || active.Intent.SubjectId != id))
        {
            throw new InvalidOperationException("The asynchronous update target changed.");
        }
    }

    private async Task<ScimResourceSnapshot> StageUpdateAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimWriteGuard? guard,
        ScimResourceInput? replacement,
        string operation,
        ImmutableArray<ScimPatchOperation> publicationPatch,
        ScimPreparedCredentialChange? credential,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        var run = new UpdateRun(
            this,
            scope,
            type,
            id,
            guard,
            replacement,
            operation,
            publicationPatch,
            session);

        if (await run
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false) is { } confirmed)
        {
            return confirmed;
        }

        await run
            .LoadProtectedAsync(cancellationToken)
            .ConfigureAwait(false);

        var input = await run
            .ApplyInputAsync(cancellationToken)
            .ConfigureAwait(false);

        await run
            .AssignServerValuesAsync(cancellationToken)
            .ConfigureAwait(false);

        var protectedChanges = await run
            .StageProtectedAsync(credential, cancellationToken)
            .ConfigureAwait(false);

        return await run
            .FinishAsync(input, protectedChanges, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Reports whether the journal entry of the current revision proves that this caller already applied the same
    /// write, so a failed precondition can return the confirmed representation.
    /// </summary>
    private static bool ConfirmsRepeatedWrite(
        ScimJournalEntry? journal,
        IScimWriteConfirmation confirmation,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        string operation,
        ScimResourceRecord row,
        ScimResourceSnapshot visible
    ) => journal?.WriteConfirmation is { } proof
        && journal.Operation == operation
        && journal.ActorId == scope.ActorId
        && journal.TenantId == scope.TenantId
        && journal.SourceId == scope.SourceId
        && journal.ResourceId == id
        && journal.ResourceType == type.Name
        && journal.SchemaId == type.BaseSchema.Id
        && journal.PreviousRevision == row.Revision - 1
        && confirmation.Matches(journal.OperationId, visible, proof);

    /// <summary>Keeps read-only group memberships and the endpoint client token that a request cannot resend.</summary>
    private static void RetainServerFields(
        ScimResourceTypeDefinition type,
        JsonObject previous,
        JsonObject desired
    )
    {
        if (previous[ScimAttributeNames.Groups] is { } groups
            && !desired.ContainsKey(ScimAttributeNames.Groups)
            && type.BaseSchema.TryGetAttribute(ScimAttributeNames.Groups, out var attribute)
            && attribute.Mutability == ScimMutability.ReadOnly)
        {
            desired[ScimAttributeNames.Groups] = groups.DeepClone();
        }

        if (previous[ScimAttributeNames.ClientToken] is { } clientToken
            && type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id)
        {
            desired[ScimAttributeNames.ClientToken] = clientToken.DeepClone();
        }
    }

    /// <summary>Writes the changed identity columns and the user detail row of an updated resource.</summary>
    private ScimResourceRecord StageUpdatedIdentity(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        (ScimResourceRecord Row, ScimResourceSnapshot Snapshot) current,
        ScimUser? user,
        JsonElement fields,
        ScimPreparedCredentialChange? credential,
        ScimCreateSession session
    )
    {
        var identity = TrackCurrent(current.Row);
        var entry = _context.Entry(identity);
        var external = String(fields, ScimAttributeNames.ExternalId);
        ValidateExternalId(external);
        entry.Property(row => row.ExternalId)
            .CurrentValue = external;

        if (IsUser(type)
            || IsGroup(type))
        {
            var displayName = String(fields, ScimAttributeNames.DisplayName);
            ValidateGroupName(type, displayName);
            entry.Property(row => row.DisplayName)
                .CurrentValue = displayName;
        }

        entry.Property(row => row.ModifiedUtcTicks)
            .CurrentValue = _clock.GetUtcNow()
            .UtcTicks;

        entry.Property(row => row.Revision)
            .CurrentValue = checked(current.Row.Revision + 1);

        ScimChannelState.AdvanceBase(scope, entry);
        ScimIdentitySearchKeys.Apply(identity, scope, ScimTextOrderOptions.Of(_context));
        _context.ChangeTracker.DetectChanges();
        session.Approve(entry);
        if (user is null)
        {
            return identity;
        }

        var userEntry = _context.Entry(user);
        var nextUser = UserRow(scope, identity.StorageKey, fields);
        userEntry.Property(value => value.UserName)
            .CurrentValue = nextUser.UserName;

        userEntry.Property(value => value.ComparisonKey)
            .CurrentValue = nextUser.ComparisonKey;

        userEntry.Property(value => value.ScopedNameKey)
            .CurrentValue = nextUser.ScopedNameKey;

        userEntry.Property(value => value.Active)
            .CurrentValue = nextUser.Active;

        ScimIdentitySearchKeys.Apply(user);
        if (credential is not null)
        {
            user.PasswordVerifier = credential.Verifier;
        }

        _context.ChangeTracker.DetectChanges();
        session.Approve(userEntry);

        return identity;
    }

    /// <summary>
    /// Decides whether a protected path keeps a value after an update: a submitted change decides first, then the
    /// stored private values and the assigned paths.
    /// </summary>
    private sealed class ProtectedPaths
    {
        private readonly HashSet<string> _assigned;
        private readonly ImmutableArray<ScimWriteOnlyInput> _changes;
        private readonly JsonElement _current;
        private readonly ScimPatchResult? _patchResult;
        private readonly JsonElement _requestedFields;
        private readonly ScimProvisioningScope _scope;
        private readonly Dictionary<string, JsonElement> _storedPrivate;
        private readonly ScimResourceTypeDefinition _type;
        private HashSet<string>? _retainedPrivatePaths;

        public ProtectedPaths(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            JsonElement current,
            JsonElement requestedFields,
            ImmutableArray<ScimWriteOnlyInput> changes,
            Dictionary<string, JsonElement> storedPrivate,
            HashSet<string> assigned,
            ScimPatchResult? patchResult
        )
        {
            _scope = scope;
            _type = type;
            _current = current;
            _requestedFields = requestedFields;
            _changes = changes;
            _storedPrivate = storedPrivate;
            _assigned = assigned;
            _patchResult = patchResult;
        }

        public bool Contains(
            string pointer
        )
        {
            foreach (var item in _changes)
            {
                if (item.Path == pointer)
                {
                    return !ScimScalarComparison.IsUnassigned(item.GetValue());
                }
            }

            if (_storedPrivate.Count == 0)
            {
                return _assigned.Contains(pointer);
            }

            _retainedPrivatePaths ??= ScimCustomCredentialStore.RetainedPaths(
                _scope,
                _type,
                _current,
                _requestedFields,
                _storedPrivate,
                _patchResult);

            return _retainedPrivatePaths.Contains(pointer)
                || (!_storedPrivate.ContainsKey(pointer) && _assigned.Contains(pointer));
        }
    }
}
