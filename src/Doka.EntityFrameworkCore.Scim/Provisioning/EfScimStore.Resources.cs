namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <inheritdoc />
    public Task<ScimResourceSnapshot> CreateAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(input);
        ScimGrantedSnapshot.RequireIdentity(scope, type);

        return CreateResourceAsync(
            scope,
            type,
            input,
            null,
            (snapshot, reader) => ScimGrantedSnapshot.Project(snapshot, reader, type),
            true,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ScimResourceSnapshot?> GetAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(id);
        _context
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        if (_context.Database.CurrentTransaction is not null)
        {
            return await ReadAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return await ScimStoreExecution
            .ReadAsync(_context, ScimRowLocking.StoreIsolation(_context), ReadAsync, cancellationToken)
            .ConfigureAwait(false);

        async Task<ScimResourceSnapshot?> ReadAsync(
            CancellationToken readCancellationToken
        )
        {
            await ScimReferenceSource
                .EnsureAsync(_context, scope, null, readCancellationToken)
                .ConfigureAwait(false);

            var current = await CurrentAsync(scope, type, id, ScimDeviceAccessMode.Read, true, readCancellationToken)
                .ConfigureAwait(false);

            if (current is null)
            {
                return null;
            }

            var view = await ScimChannelState
                .ViewAsync(_context, scope, current.Value.Snapshot, readCancellationToken)
                .ConfigureAwait(false);

            return ScimGrantedSnapshot.Project(view, scope, type);
        }
    }

    /// <inheritdoc />
    public Task<ScimResourceSnapshot> ReplaceAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimResourceInput input,
        ScimWriteGuard? guard,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(input);

        return UpdateAsync(
            scope,
            type,
            id,
            guard,
            input,
            "replace",
            default,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ScimResourceSnapshot> PatchAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ImmutableArray<ScimPatchOperation> operations,
        ScimWriteGuard? guard,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(id);

        return UpdateAsync(
            scope,
            type,
            id,
            guard,
            null,
            "patch",
            operations,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task DeleteAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimWriteGuard? guard,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(id);

        return RunTargetUnitAsync(
            scope,
            type,
            id,
            async session =>
            {
                if (session.AsyncExecution is { } active
                    && (active.Intent.Method != ScimHttpMethods.Delete
                        || active.Intent.ResourceType != type.Name
                        || active.Intent.SubjectId != id))
                {
                    throw new InvalidOperationException("The asynchronous delete target changed.");
                }

                await ScimReferenceSource
                    .EnsureAsync(_context, scope, session, cancellationToken)
                    .ConfigureAwait(false);

                var current = await RequiredAsync(
                        scope,
                        type,
                        id,
                        guard,
                        ScimDeviceAccessMode.Delete,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id)
                {
                    await StageEnterpriseReferenceDeletionAsync(scope, current.Row, session, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (ScimDeviceGrants.Applies(type)
                    || ScimDeviceCredentialStore.HasCustomFields(type))
                {
                    await ScimDeviceCredentialStore
                        .StageDeleteAsync(_context, current.Row, session, cancellationToken)
                        .ConfigureAwait(false);
                }

                await ScimCustomCredentialStore
                    .DeleteAsync(_context, current.Row, session, cancellationToken)
                    .ConfigureAwait(false);

                await StageCarrierDeleteAsync(session, current.Row.StorageKey, cancellationToken)
                    .ConfigureAwait(false);

                await ScimChannelState
                    .StageDeleteAsync(_context, session, current.Row.StorageKey, cancellationToken)
                    .ConfigureAwait(false);

                await ScimAttributeRepository
                    .StageDeleteAsync(_context, current.Row, session, cancellationToken)
                    .ConfigureAwait(false);

                if (IsUser(type))
                {
                    session.Approve(
                        _context.Remove(
                            await RequiredDetailAsync<ScimUser>(current.Row, cancellationToken)
                                .ConfigureAwait(false)));
                }
                else if (IsGroup(type))
                {
                    session.Approve(
                        _context.Remove(
                            await RequiredDetailAsync<ScimGroup>(current.Row, cancellationToken)
                                .ConfigureAwait(false)));
                }

                var deleting = TrackCurrent(current.Row);
                await RecordChangeAsync(
                        scope,
                        type,
                        deleting,
                        current.Snapshot,
                        null,
                        "delete",
                        session,
                        [],
                        default,
                        null,
                        null,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                return true;
            },
            AccountWriteLocks(scope, type, id),
            ScimMembershipTarget.FieldForSchema(type.BaseSchema.Id) switch
            {
                ScimAttributeNames.Members or ScimAttributeNames.Groups => new MembershipWriteLock(),
                _ => null,
            },
            cancellationToken);
    }

    private async Task<TResult> CreateResourceAsync<TResult>(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        string? subjectDigest,
        Func<ScimResourceSnapshot, ScimProvisioningScope, TResult> result,
        bool releaseSnapshot,
        CancellationToken cancellationToken
    )
    {
        await EnsureIrkTagKeyAsync(scope, type, input, default, cancellationToken)
            .ConfigureAwait(false);

        var create = await PrepareCreateAsync(scope, type, input, null, releaseSnapshot, cancellationToken)
            .ConfigureAwait(false);

        var catalog = new ScimCreateTypeBindings([type]);
        string? attemptedKey = null;
        try
        {
            return await RepeatRolledBackCreateAsync(
                    () => RunUnitAsync(
                        scope,
                        async session =>
                        {
                            await ScimReferenceSource
                                .EnsureAsync(_context, scope, session, cancellationToken)
                                .ConfigureAwait(false);

                            await catalog
                                .EnsureTypeAsync(_context, scope, type, cancellationToken)
                                .ConfigureAwait(false);

                            await RequireTextOrderAsync(session, cancellationToken)
                                .ConfigureAwait(false);

                            var identity = create.Reserve(session);
                            if (subjectDigest is not null)
                            {
                                if (await _context
                                    .Set<ScimSubjectBindingRecord>()
                                    .AnyAsync(row => row.SubjectDigest == subjectDigest, cancellationToken)
                                    .ConfigureAwait(false))
                                {
                                    throw OccupiedSubject();
                                }

                                attemptedKey = identity.StorageKey;
                                session.Approve(
                                    _context.Add(new ScimSubjectBindingRecord(subjectDigest, identity.StorageKey)));
                            }

                            var snapshot = await create
                                .Apply(session, identity)
                                .ConfigureAwait(false);

                            var reader = session.AsyncExecution is null
                                ? scope
                                : scope.CompletionReadScope;

                            if (releaseSnapshot)
                            {
                                snapshot = await WithManagerDisplayAsync(reader, type, snapshot, cancellationToken)
                                    .ConfigureAwait(false);
                            }

                            return result(snapshot, reader);
                        },
                        true,
                        type,
                        false,
                        null,
                        catalog,
                        create.HasMembers
                            ? new MembershipWriteLock()
                            : null,
                        cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (subjectDigest is not null
            && attemptedKey is not null
            && error is DbUpdateException
                or DbException
                or RolledBackInventoryConflict
                or ScimProtocolException
                {
                    Status: ScimHttpStatusCodes.Conflict, ScimType: ScimErrorKeywords.Uniqueness,
                })
        {
            if (await _context
                .Set<ScimSubjectBindingRecord>()
                .AsNoTracking()
                .AnyAsync(
                    row => row.SubjectDigest == subjectDigest && row.StorageKey != attemptedKey,
                    cancellationToken)
                .ConfigureAwait(false))
            {
                throw OccupiedSubject();
            }

            throw;
        }
    }

    // WHY: Under serializable isolation PostgreSQL can end one of two creates that touch no common resource, because
    // its predicate locks cover whole index pages; the loser may even learn it only at the commit. The other engines
    // keep reporting such a loser as busy. The unit was
    // rolled back, so running it again lets the loser succeed or observe the winner instead of reporting a busy
    // store. Host mappings run again on each attempt. A host strategy that retries on failure already starts the
    // whole unit again, so this loop then stays out of the way.
    private async Task<TResult> RepeatRolledBackCreateAsync<TResult>(
        Func<Task<TResult>> unit,
        CancellationToken cancellationToken
    )
    {
        var session = _context.GetService<ScimCreateSession>();
        for (var attempt = 0;; attempt++)
        {
            try
            {
                return await unit()
                    .ConfigureAwait(false);
            }
            catch (RolledBackInventoryConflict) when (attempt < 4
                && _context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL"
                && !session.IsQuarantined
                && !ScimStoreExecution.HostRetries(_context))
            {
                ScimTelemetry.Repeat("mutation");
                await ScimConflictBackoff
                    .DelayAsync(attempt, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static ScimProtocolException OccupiedSubject()
        => new(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
}
