namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <inheritdoc />
    public Task<IReadOnlyList<ScimResourceSnapshot>> CreateCycleAsync(
        IReadOnlyList<ScimBulkCreate> creates,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(creates);

        return CreateCycleAsync(creates, null, cancellationToken);
    }

    internal async Task<IReadOnlyList<ScimResourceSnapshot>> CreateCycleAsync(
        IReadOnlyList<ScimBulkCreate> creates,
        IReadOnlyList<ScimAsyncExecution>? pending,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(creates);
        if (creates.Count == 0)
        {
            throw new ArgumentException("Expected a nonempty dependency component.", nameof(creates));
        }

        var scope = creates[0].Scope;
        var ids = ReserveCycleIds(creates, pending is null);
        var prepared = new PreparedCreate[creates.Count];
        for (var i = 0; i < creates.Count; i++)
        {
            var item = creates[i];
            try
            {
                ScimGrantedSnapshot.RequireIdentity(item.Scope, item.Type);
                prepared[i] = await PrepareCreateAsync(
                        item.Scope,
                        item.Type,
                        item.Input,
                        item.ReservedId,
                        true,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ScimProtocolException failure)
            {
                throw new ScimBulkCycleException(i, failure);
            }
        }

        var cycle = new BulkCycle(
            creates,
            pending,
            prepared,
            ids,
            new ScimCreateTypeBindings(creates.Select(create => create.Type)));

        return await RunUnitAsync<IReadOnlyList<ScimResourceSnapshot>>(
                scope,
                (session, unitCancellationToken) => ApplyCycleAsync(cycle, session, unitCancellationToken),
                true,
                null,
                true,
                null,
                cycle.Catalog,
                prepared.Any(create => create.HasMembers)
                    ? new MembershipWriteLock()
                    : null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Requires one inventory and actor for the whole component and returns its distinct reserved ids; a repeated id
    /// would need a circular reference inside the original inventory.
    /// </summary>
    private HashSet<string> ReserveCycleIds(
        IReadOnlyList<ScimBulkCreate> creates,
        bool validateIds
    )
    {
        var scope = creates[0].Scope;
        var ids = new HashSet<string>(StringComparer.Ordinal);

        // WHY: The read-only list is walked by index like the preparation pass; foreach would go through its
        // interface enumerator.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < creates.Count; i++)
        {
            var item = creates[i];
            if (validateIds)
            {
                IdAllocator.Validate(item.Scope.TenantId, item.Scope.SourceId, item.Type.Name, item.ReservedId);
            }

            if (item.Scope.TenantId != scope.TenantId
                || item.Scope.SourceId != scope.SourceId
                || item.Scope.ActorId != scope.ActorId
                || item.Scope.ServiceBase != scope.ServiceBase
                || !ids.Add(item.ReservedId))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Conflict,
                    null,
                    "Circular references cannot be bound within the original inventory.");
            }
        }

        return ids;
    }

    private async Task<IReadOnlyList<ScimResourceSnapshot>> ApplyCycleAsync(
        BulkCycle cycle,
        ScimCreateSession session,
        CancellationToken cancellationToken
    )
    {
        await RequireTextOrderAsync(session, cancellationToken)
            .ConfigureAwait(false);

        var run = new CycleRun(this, cycle, session);
        try
        {
            await run
                .ReserveAsync(cancellationToken)
                .ConfigureAwait(false);

            await run
                .BindAsync(cancellationToken)
                .ConfigureAwait(false);

            await run
                .ApplyAsync(cancellationToken)
                .ConfigureAwait(false);

            await run
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return run.Snapshots;
        }
        catch (ScimProtocolException failure) when (run.ActiveMember.HasValue)
        {
            throw new ScimBulkCycleException(run.ActiveMember.Value, failure);
        }
        finally
        {
            session.AsyncExecution = null;
        }
    }

    private static void RequireFreeReservations(
        int existing,
        int expected
    )
    {
        if (existing != expected)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                null,
                "A reserved resource identity is unavailable.");
        }
    }

    /// <summary>
    /// Records the first binding of a type name and reports whether it is new; a later member must bind the same
    /// endpoint and base schema.
    /// </summary>
    private static bool IsNewBinding(
        Dictionary<string, ScimResourceTypeDefinition> bindings,
        ScimResourceTypeDefinition type
    )
    {
        if (bindings.TryAdd(type.Name, type))
        {
            return true;
        }

        if (bindings[type.Name].Endpoint != type.Endpoint
            || bindings[type.Name].BaseSchema.Id != type.BaseSchema.Id)
        {
            throw ScimReferenceSource.EndpointMismatch();
        }

        return false;
    }

    private static void RequireDistinctUserName(
        ScimCreateSession session,
        HashSet<string> userNames
    )
    {
        if (session.NameClaim is { } user
            && !userNames.Add(user.ComparisonKey))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Conflict,
                ScimErrorKeywords.Uniqueness,
                "The user name is already assigned.");
        }
    }

    private static void AddSubjectCheck(
        ScimCreateSession session,
        int index,
        Func<CancellationToken, Task> subjectCheck
    ) => session.AddCommitCheck(async cancellationToken =>
    {
        try
        {
            await subjectCheck(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error)
        {
            throw new ScimBulkCycleException(index, error);
        }
    });

    private static void AddCompletionCheck(
        ScimCreateSession session,
        int index,
        Func<ScimResourceSnapshot, CancellationToken, Task> check,
        ScimResourceSnapshot[] snapshots
    ) => session.AddCommitCheck(async cancellationToken =>
    {
        try
        {
            await check(snapshots[index], cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error)
        {
            throw new ScimBulkCycleException(index, error);
        }
    });

    /// <summary>The prepared members of one bulk dependency component.</summary>
    private sealed record BulkCycle(
        IReadOnlyList<ScimBulkCreate> Creates,
        IReadOnlyList<ScimAsyncExecution>? Pending,
        PreparedCreate[] Prepared,
        HashSet<string> Ids,
        ScimCreateTypeBindings Catalog
    );

    /// <summary>
    ///     Owns one bulk dependency component inside its unit: the reserved subjects, the queued operations, the
    ///     snapshots and the member whose failure is reported.
    /// </summary>
    private sealed class CycleRun
    {
        private readonly BulkCycle _cycle;
        private readonly ScimAsyncOperation[] _operations;
        private readonly ScimProvisioningScope _scope;
        private readonly ScimCreateSession _session;
        private readonly EfScimStore<TContext> _store;
        private readonly ScimResourceRecord[] _subjects;
        private readonly HashSet<string> _userNames = new(StringComparer.Ordinal);

        public CycleRun(
            EfScimStore<TContext> store,
            BulkCycle cycle,
            ScimCreateSession session
        )
        {
            _store = store;
            _cycle = cycle;
            _session = session;
            _scope = cycle.Creates[0].Scope;
            _subjects = new ScimResourceRecord[cycle.Creates.Count];
            _operations = new ScimAsyncOperation[cycle.Creates.Count];
            Snapshots = new ScimResourceSnapshot[cycle.Creates.Count];
        }

        public int? ActiveMember { get; private set; }

        public ScimResourceSnapshot[] Snapshots { get; }

        /// <summary>
        ///     Requires the reserved identities to be free, or held by the queued operation being resumed.
        /// </summary>
        public async Task ReserveAsync(
            CancellationToken cancellationToken
        )
        {
            var existing = 0;
            foreach (var keys in _cycle
                .Ids
                .Select(id => ScimIdentityReservation.KeyFor(_scope.TenantId, _scope.SourceId, id))
                .Chunk(128))
            {
                existing += await _store
                    ._context
                    .Set<ScimIdentityReservation>()
                    .CountAsync(row => keys.Contains(row.ReservationKey), cancellationToken)
                    .ConfigureAwait(false);
            }

            RequireFreeReservations(
                existing,
                _cycle.Pending is null
                    ? 0
                    : _cycle.Creates.Count);

            await ScimReferenceSource
                .EnsureAsync(_store._context, _scope, _session, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Binds every member type, begins the queued operations and reserves the member identities.</summary>
        public async Task BindAsync(
            CancellationToken cancellationToken
        )
        {
            var (creates, pending, prepared, _, catalog) = _cycle;
            var bindings = new Dictionary<string, ScimResourceTypeDefinition>(StringComparer.Ordinal);
            for (var i = 0; i < creates.Count; i++)
            {
                ActiveMember = i;
                var type = creates[i].Type;
                if (IsNewBinding(bindings, type))
                {
                    await catalog
                        .EnsureTypeAsync(_store._context, _scope, type, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (pending is not null)
                {
                    _session.AsyncExecution = pending[i];
                    _operations[i] = await pending[i]
                        .Begin(creates[i].Scope, cancellationToken)
                        .ConfigureAwait(false);
                }

                _subjects[i] = prepared[i]
                    .Reserve(_session);
            }

            // WHY: Referenced resources must exist for membership validation inside this private transaction.
            await ScimJournalInventory
                .RequireAsync(_store._context, _scope, _session, cancellationToken)
                .ConfigureAwait(false);

            await _session
                .FlushComponentAsync(_store._context, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Applies every member, groups last, and flushes each one.</summary>
        public async Task ApplyAsync(
            CancellationToken cancellationToken
        )
        {
            var creates = _cycle.Creates;

            // WHY: Group membership can advance a peer's revision. Establish the peer's create revision first.
            foreach (var i in Enumerable
                .Range(0, creates.Count)
                .OrderBy(index => IsGroup(creates[index].Type)))
            {
                ActiveMember = i;
                _session.AsyncExecution = _cycle.Pending?[i];
                Snapshots[i] = await _cycle
                    .Prepared[i]
                    .Apply(_session, _subjects[i], cancellationToken)
                    .ConfigureAwait(false);

                RequireDistinctUserName(_session, _userNames);
                await _session
                    .FlushComponentAsync(_store._context, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        /// <summary>
        ///     Rereads advanced memberships, projects every member for its reader and completes queued work.
        /// </summary>
        public async Task CompleteAsync(
            CancellationToken cancellationToken
        )
        {
            for (var i = 0; i < _cycle.Creates.Count; i++)
            {
                ActiveMember = i;
                await CompleteMemberAsync(i, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        private async Task CompleteMemberAsync(
            int i,
            CancellationToken cancellationToken
        )
        {
            var item = _cycle.Creates[i];
            if (_subjects[i].Revision != Snapshots[i].Revision)
            {
                var body = ScimJsonValues.Object(Snapshots[i].Resource);
                await ScimMembershipRepository
                    .ReadAsync(_store._context, item.Scope, _subjects[i], body, cancellationToken)
                    .ConfigureAwait(false);

                Snapshots[i] = Snapshot(body, _subjects[i]);
            }

            if (i > 0
                && item.Scope.SubjectCommitCheck is { } subjectCheck)
            {
                AddSubjectCheck(_session, i, subjectCheck);
            }

            var pending = _cycle.Pending;
            var reader = pending is null
                ? item.Scope
                : item.Scope.CreateCompletionReadScope();

            var channelView = await ScimChannelState
                .ViewAsync(_store._context, reader, Snapshots[i], cancellationToken)
                .ConfigureAwait(false);

            var visible = await _store
                .WithManagerDisplayAsync(reader, item.Type, channelView, cancellationToken)
                .ConfigureAwait(false);

            Snapshots[i] = ScimGrantedSnapshot.Project(visible, reader, item.Type);
            if (pending is null)
            {
                return;
            }

            Snapshots[i] = _store._devices.ForCompletion(item.Scope, item.Type, Snapshots[i]);
            if (item.Scope.CompletionCheck is { } check)
            {
                AddCompletionCheck(_session, i, check, Snapshots);
            }

            await pending[i]
                .CompleteAsync(_operations[i], Snapshots[i], item.Type, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
