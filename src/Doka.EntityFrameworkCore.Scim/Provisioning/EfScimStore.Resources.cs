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

        return ObserveAsync(
            scope,
            ScimHttpMethods.Post,
            observed =>
            {
                ScimGrantedSnapshot.RequireIdentity(observed, type);

                return CreateResourceAsync(
                    observed,
                    type,
                    input,
                    null,
                    (snapshot, reader) => ScimGrantedSnapshot.Project(snapshot, reader, type),
                    true,
                    cancellationToken);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ScimResourceSnapshot?> GetAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(id);

        return ObserveAsync(
            scope,
            ScimHttpMethods.Get,
            observed => GetResourceAsync(observed, type, id, cancellationToken),
            cancellationToken);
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

        return ObserveAsync(
            scope,
            ScimHttpMethods.Put,
            observed => UpdateAsync(
                observed,
                type,
                id,
                guard,
                input,
                "replace",
                default,
                cancellationToken),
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

        return ObserveAsync(
            scope,
            ScimHttpMethods.Patch,
            observed => UpdateAsync(
                observed,
                type,
                id,
                guard,
                null,
                "patch",
                operations,
                cancellationToken),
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

        return ObserveAsync(
            scope,
            ScimHttpMethods.Delete,
            observed => DeleteResourceAsync(observed, type, id, guard, cancellationToken),
            cancellationToken);
    }

    private async Task<ScimResourceSnapshot?> GetResourceAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    )
    {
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

    private Task<bool> DeleteResourceAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimWriteGuard? guard,
        CancellationToken cancellationToken
    ) => RunTargetUnitAsync(
        scope,
        type,
        id,
        async (session, unitCancellationToken) =>
        {
            if (session.AsyncExecution is { } active
                && (active.Intent.Method != ScimHttpMethods.Delete
                    || active.Intent.ResourceType != type.Name
                    || active.Intent.SubjectId != id))
            {
                throw new InvalidOperationException("The asynchronous delete target changed.");
            }

            await ScimReferenceSource
                .EnsureAsync(_context, scope, session, unitCancellationToken)
                .ConfigureAwait(false);

            var current = await RequiredAsync(
                    scope,
                    type,
                    id,
                    guard,
                    ScimDeviceAccessMode.Delete,
                    unitCancellationToken)
                .ConfigureAwait(false);

            if (type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id)
            {
                await StageEnterpriseReferenceDeletionAsync(scope, current.Row, session, unitCancellationToken)
                    .ConfigureAwait(false);
            }

            if (ScimDeviceGrants.Applies(type)
                || ScimDeviceCredentialStore.HasCustomFields(type))
            {
                await ScimDeviceCredentialStore
                    .StageDeleteAsync(_context, current.Row, session, unitCancellationToken)
                    .ConfigureAwait(false);
            }

            await ScimCustomCredentialStore
                .DeleteAsync(_context, current.Row, session, unitCancellationToken)
                .ConfigureAwait(false);

            await StageCarrierDeleteAsync(session, current.Row.StorageKey, unitCancellationToken)
                .ConfigureAwait(false);

            await ScimChannelState
                .StageDeleteAsync(_context, session, current.Row.StorageKey, unitCancellationToken)
                .ConfigureAwait(false);

            await ScimAttributeRepository
                .StageDeleteAsync(_context, current.Row, session, unitCancellationToken)
                .ConfigureAwait(false);

            if (IsUser(type))
            {
                session.Approve(
                    _context.Remove(
                        await RequiredDetailAsync<ScimUser>(current.Row, unitCancellationToken)
                            .ConfigureAwait(false)));
            }
            else if (IsGroup(type))
            {
                session.Approve(
                    _context.Remove(
                        await RequiredDetailAsync<ScimGroup>(current.Row, unitCancellationToken)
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
                    unitCancellationToken)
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
                    attemptCancellationToken => RunUnitAsync(
                        scope,
                        async (session, unitCancellationToken) =>
                        {
                            await ScimReferenceSource
                                .EnsureAsync(_context, scope, session, unitCancellationToken)
                                .ConfigureAwait(false);

                            await catalog
                                .EnsureTypeAsync(_context, scope, type, unitCancellationToken)
                                .ConfigureAwait(false);

                            await RequireTextOrderAsync(session, unitCancellationToken)
                                .ConfigureAwait(false);

                            await RequireKeysAsync(scope, null, unitCancellationToken)
                                .ConfigureAwait(false);

                            var identity = create.Reserve(session);
                            if (subjectDigest is not null)
                            {
                                if (await _context
                                    .Set<ScimSubjectBindingRecord>()
                                    .AnyAsync(row => row.SubjectDigest == subjectDigest, unitCancellationToken)
                                    .ConfigureAwait(false))
                                {
                                    throw OccupiedSubject();
                                }

                                attemptedKey = identity.StorageKey;
                                session.Approve(
                                    _context.Add(new ScimSubjectBindingRecord(subjectDigest, identity.StorageKey)));
                            }

                            var snapshot = await create
                                .Apply(session, identity, unitCancellationToken)
                                .ConfigureAwait(false);

                            var reader = session.AsyncExecution is null
                                ? scope
                                : scope.CreateCompletionReadScope();

                            if (releaseSnapshot)
                            {
                                snapshot = await WithManagerDisplayAsync(reader, type, snapshot, unitCancellationToken)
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
                        attemptCancellationToken),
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
        Func<CancellationToken, Task<TResult>> unitAsync,
        CancellationToken cancellationToken
    ) => _context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL"
        ? await RepeatRolledBackUnitAsync("mutation", unitAsync, cancellationToken)
            .ConfigureAwait(false)
        : await unitAsync(cancellationToken)
            .ConfigureAwait(false);

    private static ScimProtocolException OccupiedSubject()
        => new(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
}
