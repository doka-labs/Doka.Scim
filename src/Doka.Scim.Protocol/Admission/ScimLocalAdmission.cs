namespace Doka.Scim.Protocol.Admission;

/// <summary>Thread-safe single-instance admission, with FIFO or non-displacing newest-first bounded wait.</summary>
[PublicAPI]
public sealed class ScimLocalAdmission : IScimAdmissionCoordinator
{
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly ScimAdmissionOptions _options;
    private readonly LinkedList<Waiter> _waiting = [];
    private int _requests;
    private int _reservations;
    private int _workers;

    /// <summary>Creates an isolated budget for one provider host.</summary>
    public ScimLocalAdmission(
        ScimAdmissionOptions options,
        TimeProvider clock
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Capacity);
        if (options.QueueCapacity is <= 0
            || options.MaximumWait <= TimeSpan.Zero
            || options.MaximumWait.TotalMilliseconds > uint.MaxValue - 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        _options = options;
        _clock = clock;
    }

    // WHY: IScimAdmissionCoordinator.TryEnterAsync prescribes ValueTask.
    /// <inheritdoc />
    public ValueTask<IScimAdmissionLease?> TryEnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(TryEnter(use));
    }

    // WHY: IScimAdmissionCoordinator.EnterAsync prescribes ValueTask.
    /// <inheritdoc />
    public ValueTask<IScimAdmissionLease> EnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireDefined(use);
        LinkedListNode<Waiter> waiter;
        CancellationTokenSource timeout;
        lock (_gate)
        {
            if (TryEnter(use) is { } permit)
            {
                return ValueTask.FromResult(permit);
            }

            if (!_options.AllowWaiting)
            {
                throw ScimAdmissionRefusals.Overloaded(ScimAdmissionRefusal.Occupied);
            }

            // WHY: The constructor requires a positive queue limit, so a full queue always has an oldest entry.
            if (_waiting.Count >= _options.EffectiveQueueCapacity
                && _waiting.First is { } oldest)
            {
                // WHY: All waits have the same maximum duration, so the oldest entry expires first under either service
                // order.
                if (!WaitEnded(oldest.Value))
                {
                    throw ScimAdmissionRefusals.Overloaded(ScimAdmissionRefusal.QueueFull);
                }

                _waiting.RemoveFirst();
                oldest.Value.Reject();
            }

            waiter = new LinkedListNode<Waiter>(new Waiter(_clock.GetTimestamp(), use, cancellationToken));
            timeout = new CancellationTokenSource(_options.MaximumWait, _clock);
            _waiting.AddLast(waiter);
        }

        return new ValueTask<IScimAdmissionLease>(WaitAsync(waiter, timeout));
    }

    /// <summary>Immediately obtains local capacity without queueing.</summary>
    /// <param name="use">What the permit covers. It labels the permit for diagnosis and never changes its cost.</param>
    public IScimAdmissionLease? TryEnter(
        ScimAdmissionUse use
    )
    {
        RequireDefined(use);
        lock (_gate)
        {
            if (_requests + _workers + _reservations >= _options.Capacity
                || _waiting.Count != 0)
            {
                return null;
            }

            Count(use, 1);

            return new Permit(this, use);
        }
    }

    /// <summary>Reads the occupancy of this budget for operational diagnosis.</summary>
    /// <remarks>The values belong to one moment; work can start or end before the caller looks at them.</remarks>
    public ScimAdmissionSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new ScimAdmissionSnapshot(_options.Capacity, _requests, _workers, _reservations, _waiting.Count)
            {
                Scope = ScimAdmissionScope.Host,
                Queue = ScimAdmissionQueuePolicy.From(_options),
                OldestWait = _waiting.First is { } oldest
                    ? _clock.GetElapsedTime(oldest.Value.Start)
                    : null,
            };
        }
    }

    private static void RequireDefined(
        ScimAdmissionUse use
    )
    {
        if (use is not (ScimAdmissionUse.Request or ScimAdmissionUse.Worker or ScimAdmissionUse.SerialReservation))
        {
            throw new ArgumentOutOfRangeException(nameof(use), use, null);
        }
    }

    private void Count(
        ScimAdmissionUse use,
        int change
    )
    {
        switch (use)
        {
            case ScimAdmissionUse.Worker:
                _workers += change;
                break;
            case ScimAdmissionUse.SerialReservation:
                _reservations += change;
                break;
            case ScimAdmissionUse.Request:
            default:
                _requests += change;
                break;
        }
    }

    private async Task<IScimAdmissionLease> WaitAsync(
        LinkedListNode<Waiter> waiter,
        CancellationTokenSource timeout
    )
    {
        using (timeout)
        {
            // WHY: The registrations are disposed asynchronously on the struct itself, innermost first; that neither
            // blocks on a running callback nor boxes the registration for a configured await-using.
            var expiry = timeout.Token.Register(() => Remove(waiter));
            try
            {
                var abort = waiter.Value.Token.Register(() => Remove(waiter));
                try
                {
                    return await waiter.Value.Completion.Task.ConfigureAwait(false);
                }
                finally
                {
                    await abort
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
            }
            finally
            {
                await expiry
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
        }
    }

    private void Remove(
        LinkedListNode<Waiter> node
    )
    {
        lock (_gate)
        {
            if (node.List is null)
            {
                return;
            }

            _waiting.Remove(node);
            node.Value.Reject();
        }
    }

    private bool WaitEnded(
        Waiter waiter
    ) => waiter.Token.IsCancellationRequested || _clock.GetElapsedTime(waiter.Start) >= _options.MaximumWait;

    private void Release(
        ScimAdmissionUse use
    )
    {
        lock (_gate)
        {
            Count(use, -1);
            while ((_options.NewestFirst
                    ? _waiting.Last
                    : _waiting.First) is { } node)
            {
                _waiting.Remove(node);
                var waiter = node.Value;
                if (WaitEnded(waiter))
                {
                    waiter.Reject();
                    continue;
                }

                Count(waiter.Use, 1);
                waiter.Completion.SetResult(new Permit(this, waiter.Use));

                return;
            }
        }
    }

    private sealed class Waiter
    {
        public Waiter(
            long start,
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        )
        {
            Token = cancellationToken;
            Start = start;
            Use = use;
        }

        internal ScimAdmissionUse Use { get; }

        internal CancellationToken Token { get; }
        internal long Start { get; }

        internal TaskCompletionSource<IScimAdmissionLease> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Reject()
        {
            if (Token.IsCancellationRequested)
            {
                Completion.SetCanceled(Token);
            }
            else
            {
                Completion.SetException(ScimAdmissionRefusals.Overloaded(ScimAdmissionRefusal.Expired));
            }
        }
    }

    private sealed class Permit : IScimAdmissionLease
    {
        private readonly ScimAdmissionUse _use;
        private ScimLocalAdmission? _owner;

        public Permit(
            ScimLocalAdmission owner,
            ScimAdmissionUse use
        )
        {
            _owner = owner;
            _use = use;
        }

        public void Dispose() => Interlocked
            .Exchange(ref _owner, null)
            ?.Release(_use);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
