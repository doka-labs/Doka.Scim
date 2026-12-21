using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

/// <summary>A coordinator of the host's own that a test makes fail the way a coordination service does.</summary>
internal sealed class ScimFailingAdmission : IScimAdmissionCoordinator
{
    private const string Detail = "Coordination service unavailable.";
    internal const string NotDatabase = "not-database";
    internal const string Database = "database";

    private readonly ScimLocalAdmission _budget = new(new ScimAdmissionOptions(), TimeProvider.System);
    private readonly Lock _gate = new();
    private int _entries;
    private int _failingEntry;
    private Func<Exception>? _failure;
    private int _refusalsAwaited;
    private TaskCompletionSource? _refused;
    private bool _workerOnly;

    /// <summary>Whether a permit fails when the host returns it.</summary>
    internal bool FailsReturn { get; set; }

    public async ValueTask<IScimAdmissionLease> EnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    )
    {
        ThrowIfFailing(use);
        return new Lease(this, await _budget.EnterAsync(use, cancellationToken));
    }

    public async ValueTask<IScimAdmissionLease?> TryEnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    )
    {
        ThrowIfFailing(use);

        return await _budget.TryEnterAsync(use, cancellationToken) is { } lease
            ? new Lease(this, lease)
            : null;
    }

    /// <summary>Creates the failure of one kind: a database failure or any other failure of the coordinator.</summary>
    internal static Exception Failure(
        string kind
    ) => kind == Database
        ? new StoreFailure()
        : new InvalidOperationException(Detail);

    /// <summary>Fails every entry from now on, or only the entries of the background worker.</summary>
    internal void Fail(
        Func<Exception> failure,
        bool workerOnly = false
    )
    {
        lock (_gate)
        {
            _failure = failure;
            _workerOnly = workerOnly;
            _failingEntry = 0;
        }
    }

    /// <summary>Fails only the entry with the given one-based position, counted from this call.</summary>
    internal void FailEntry(
        int position,
        Func<Exception> failure
    )
    {
        lock (_gate)
        {
            _failure = failure;
            _workerOnly = false;
            _entries = 0;
            _failingEntry = position;
        }
    }

    internal void Recover()
    {
        lock (_gate)
        {
            _failure = null;
            _failingEntry = 0;
        }
    }

    /// <summary>Completes once the given number of further entries was refused with the failure.</summary>
    internal Task RefusedAsync(
        int count
    )
    {
        lock (_gate)
        {
            _refusalsAwaited = count;
            _refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            return _refused.Task;
        }
    }

    private void ThrowIfFailing(
        ScimAdmissionUse use
    )
    {
        Exception failure;
        lock (_gate)
        {
            var entry = ++_entries;
            if (_failure is null
                || (_workerOnly && use != ScimAdmissionUse.Worker)
                || (_failingEntry != 0 && entry != _failingEntry))
            {
                return;
            }

            failure = _failure();
            if (_refused is not null
                && --_refusalsAwaited == 0)
            {
                _refused.SetResult();
            }
        }

        throw failure;
    }

    private sealed class Lease : IScimAdmissionLease
    {
        private readonly IScimAdmissionLease _inner;
        private readonly ScimFailingAdmission _owner;

        internal Lease(
            ScimFailingAdmission owner,
            IScimAdmissionLease inner
        )
        {
            _owner = owner;
            _inner = inner;
        }

        public void Dispose() => DisposeAsync()
            .AsTask()
            .GetAwaiter()
            .GetResult();

        public async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync();
            if (_owner.FailsReturn)
            {
                throw new InvalidOperationException(Detail);
            }
        }
    }

    private sealed class StoreFailure : DbException
    {
        public StoreFailure() : base(Detail) { }
    }
}
