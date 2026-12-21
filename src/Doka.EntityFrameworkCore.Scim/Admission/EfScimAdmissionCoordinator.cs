namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Coordinates admission across hosts sharing the same SCIM table prefix, using durable compare-and-swap updates.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class EfScimAdmissionCoordinator<TContext> : IScimAdmissionCoordinator
    where TContext : DbContext
{
    private readonly TimeProvider _clock;
    private readonly Guid _owner = Guid.NewGuid();
    private readonly IServiceScopeFactory _scopes;

    /// <summary>
    ///     Creates a coordinator using fresh contexts and the steady clock of this host for pending waits.
    /// </summary>
    public EfScimAdmissionCoordinator(
        IServiceScopeFactory scopes,
        TimeProvider clock
    )
    {
        _scopes = scopes ?? throw new ArgumentNullException(nameof(scopes));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    // WHY: IScimAdmissionCoordinator declares the ValueTask return type.
    /// <inheritdoc />
    public async ValueTask<IScimAdmissionLease?> TryEnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    ) => await AcquireAsync(use, false, cancellationToken)
        .ConfigureAwait(false);

    // WHY: IScimAdmissionCoordinator declares the ValueTask return type.
    /// <inheritdoc />
    public async ValueTask<IScimAdmissionLease> EnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    ) => await AcquireAsync(use, true, cancellationToken)
            .ConfigureAwait(false)
        ?? throw Overloaded();

    /// <summary>Updates the installation policy without releasing active work or evicting waiters.</summary>
    public Task ConfigureAsync(
        ScimAdmissionOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Capacity);
        if (options.QueueCapacity is <= 0
            || options.MaximumWait <= TimeSpan.Zero
            || options.MaximumWait.TotalMilliseconds > uint.MaxValue - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        return MutateAsync(
            state =>
            {
                state.Policy = options;
                return (true, true);
            },
            cancellationToken);
    }

    /// <summary>
    ///     Lists occupied permits of all hosts sharing the budget, each with its owner and use, for authorized
    ///     operational diagnosis. Only completion proof can release an orphan.
    /// </summary>
    public Task<ScimOutstandingPermit[]> GetOutstandingAsync(
        CancellationToken cancellationToken
    ) => MutateAsync(state => (state.Active.Values.ToArray(), false), cancellationToken);

    /// <summary>Reads the occupancy of the shared budget across all hosts for operational diagnosis.</summary>
    /// <remarks>
    ///     The snapshot shows the configured capacity, the occupied permits by their use and the queued callers
    ///     whose wait has not ended by the clock of this host. It changes nothing in the store and carries no
    ///     tenant, source, client or request data. Accepted asynchronous work that waits for a worker holds no
    ///     permit and is counted by the asynchronous store.
    /// </remarks>
    public Task<ScimAdmissionSnapshot> GetSnapshotAsync(
        CancellationToken cancellationToken
    ) => MutateAsync(
        state =>
        {
            var now = _clock.GetUtcNow();

            return (
                new ScimAdmissionSnapshot(
                    state.Policy.Capacity,
                    state.Active.Values.Count(permit => permit.Use == ScimAdmissionUse.Request),
                    state.Active.Values.Count(permit => permit.Use == ScimAdmissionUse.Worker),
                    state.Active.Values.Count(permit => permit.Use == ScimAdmissionUse.SerialReservation),
                    state.Pending.Count(waiter => waiter.Deadline > now)), false);
        },
        cancellationToken);

    /// <summary>
    ///     Releases one orphan only after the trusted application confirms completion, rollback, and cleanup of its
    ///     owner.
    /// </summary>
    public async Task<bool> RecoverAsync(
        Guid id,
        Func<ScimOutstandingPermit, CancellationToken, Task<bool>> verifyCompletion,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(verifyCompletion);
        var observed = await MutateAsync(state => (state.Active.GetValueOrDefault(id), false), cancellationToken)
            .ConfigureAwait(false);

        if (observed is null
            || !await verifyCompletion(observed, cancellationToken)
                .ConfigureAwait(false))
        {
            return false;
        }

        return await MutateAsync(
                state =>
                {
                    var released = state.Active.GetValueOrDefault(id) == observed && state.Active.Remove(id);
                    return (released, released);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<IScimAdmissionLease?> AcquireAsync(
        ScimAdmissionUse use,
        bool mayWait,
        CancellationToken cancellationToken
    )
    {
        var acquisition = new Acquisition(this, Guid.NewGuid(), use, mayWait);
        try
        {
            while (true)
            {
                var result = await MutateAsync(acquisition.Decide, cancellationToken)
                    .ConfigureAwait(false);

                if (result == State.Granted)
                {
                    return new Permit(this, acquisition.Id);
                }

                if (result == State.Denied)
                {
                    return null;
                }

                acquisition.Started = true;
                await Task
                    .Delay(TimeSpan.FromMilliseconds(10), _clock, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
            // WHY: The database may have recorded the grant or waiter before its acknowledgement failed.
            if (acquisition.ReservationAttempted)
            {
                await ReleaseAsync(acquisition.Id)
                    .ConfigureAwait(false);
            }

            throw;
        }
    }

    // WHY: Releasing a permit or waiter is cleanup that must finish even after the caller cancelled, so it takes no
    // token and the ledger update runs with CancellationToken.None.
    private Task<bool> ReleaseAsync(
        Guid id
    ) => MutateAsync(
        state =>
        {
            var changed = state.Active.Remove(id);
            changed |= state.Pending.RemoveAll(w => w.Id == id) != 0;

            return (true, changed);
        },
        CancellationToken.None);

    private async Task<T> MutateAsync<T>(
        [InstantHandle(RequireAwait = true)] Func<Ledger, (T Result, bool Changed)> update,
        CancellationToken cancellationToken
    )
    {
        // WHY: Admission uses its own short-lived unit and must survive rollback of the business transaction.
        using var suppressed = new TransactionScope(
            TransactionScopeOption.Suppress,
            TransactionScopeAsyncFlowOption.Enabled);

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var rows = db.Set<ScimAdmissionState>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = await rows
                .AsNoTracking()
                .SingleAsync(s => s.Id == 1, cancellationToken)
                .ConfigureAwait(false);

            var ledger = JsonSerializer.Deserialize<Ledger>(row.State)
                ?? throw new InvalidOperationException("Invalid shared SCIM admission state.");

            var (result, changed) = update(ledger);
            if (!changed)
            {
                return result;
            }

            var payload = JsonSerializer.Serialize(ledger);
            var revision = checked(row.Revision + 1);
            var count = await rows
                .Where(s => s.Id == 1 && s.Revision == row.Revision)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(s => s.State, payload)
                        .SetProperty(s => s.Revision, revision),
                    cancellationToken)
                .ConfigureAwait(false);

            if (count == 1)
            {
                return result;
            }
        }
    }

    private static ScimProtocolException Overloaded() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The configured SCIM operation capacity is occupied.");

    private enum State { Granted, Waiting, Denied }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Ledger
    {
        public ScimAdmissionOptions Policy { get; set; } = new();
        public Dictionary<Guid, ScimOutstandingPermit> Active { get; set; } = [];
        public List<Waiter> Pending { get; set; } = [];
        public Dictionary<Guid, Mark> Marks { get; set; } = [];
    }

    /// <summary>
    /// Holds one admission attempt across its compare-and-swap retries: a grant, a queued wait or a denial, and
    /// whether the ledger may already record its reservation.
    /// </summary>
    private sealed class Acquisition
    {
        private readonly EfScimAdmissionCoordinator<TContext> _coordinator;
        private readonly bool _mayWait;
        private readonly ScimAdmissionUse _use;

        public Acquisition(
            EfScimAdmissionCoordinator<TContext> coordinator,
            Guid id,
            ScimAdmissionUse use,
            bool mayWait
        )
        {
            _coordinator = coordinator;
            Id = id;
            _use = use;
            _mayWait = mayWait;
        }

        public Guid Id { get; }

        public bool Started { get; set; }

        public bool ReservationAttempted { get; private set; }

        public (State Result, bool Changed) Decide(
            Ledger state
        )
        {
            var now = _coordinator._clock.GetUtcNow();
            var changed = _coordinator.RemoveEnded(state, Id, now);
            if (state.Active.ContainsKey(Id))
            {
                return (State.Granted, changed);
            }

            var waiting = state.Pending.Find(w => w.Id == Id);
            if (Started && waiting is null)
            {
                return (State.Denied, changed);
            }

            var next = state.Policy.NewestFirst
                ? state.Pending.LastOrDefault()
                : state.Pending.FirstOrDefault();

            if (state.Active.Count < state.Policy.Capacity
                && (next is null || next.Id == Id))
            {
                ReservationAttempted = true;
                state.Active.Add(Id, new ScimOutstandingPermit(Id, _coordinator._owner, now) { Use = _use });
                if (waiting is not null)
                {
                    state.Pending.Remove(waiting);
                }

                return (State.Granted, true);
            }

            if (waiting is not null)
            {
                return (State.Waiting, _coordinator.MarkAlive(state, waiting, now) || changed);
            }

            if (!_mayWait
                || !state.Policy.AllowWaiting
                || state.Pending.Count >= (state.Policy.QueueCapacity ?? state.Policy.Capacity))
            {
                return (State.Denied, changed);
            }

            ReservationAttempted = true;
            var entered = new Waiter(Id, now + state.Policy.MaximumWait, _coordinator._owner, state.Policy.MaximumWait);

            state.Pending.Add(entered);
            _coordinator.MarkAlive(state, entered, now);

            return (State.Waiting, true);
        }
    }

    private sealed class Permit : IScimAdmissionLease
    {
        private readonly Lock _gate = new();
        private readonly Guid _id;
        private readonly EfScimAdmissionCoordinator<TContext> _owner1;
        private Task? _cleanup;

        public Permit(
            EfScimAdmissionCoordinator<TContext> owner,
            Guid id
        )
        {
            _owner1 = owner;
            _id = id;
        }

        public void Dispose() => DisposeAsync()
            .AsTask()
            .GetAwaiter()
            .GetResult();

        public ValueTask DisposeAsync()
        {
            lock (_gate)
            {
                if (_cleanup is null
                    || _cleanup.IsFaulted)
                {
                    _cleanup = _owner1.ReleaseAsync(_id);
                }

                return new ValueTask(_cleanup);
            }
        }
    }
}
