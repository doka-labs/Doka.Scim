using System.Threading.Channels;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

/// <summary>Counts what a host asks of its local budget and lets a test act right before a chosen entry.</summary>
internal sealed class ScimAdmissionProbe : IScimAdmissionCoordinator
{
    private readonly Lock _gate = new();
    private readonly Channel<int> _queued = Channel.CreateUnbounded<int>();
    private readonly Channel<int> _released = Channel.CreateUnbounded<int>();
    private int _attempts;
    private int _entries;
    private int _held;
    private int _peak;
    private int _waited;

    internal ScimAdmissionProbe(
        ScimAdmissionOptions options,
        TimeProvider? clock = null
    )
    {
        Budget = new ScimLocalAdmission(options, clock ?? TimeProvider.System);
    }

    /// <summary>The real budget, for a test that occupies capacity without being counted.</summary>
    internal ScimLocalAdmission Budget { get; }

    /// <summary>Waiting entries since the last <see cref="Reset" />.</summary>
    internal int Entries => Volatile.Read(ref _entries);

    /// <summary>Immediate attempts since the last <see cref="Reset" />.</summary>
    internal int Attempts => Volatile.Read(ref _attempts);

    /// <summary>Entries that had to wait in the queue since the last <see cref="Reset" />.</summary>
    internal int Waited => Volatile.Read(ref _waited);

    /// <summary>Permits the host holds right now.</summary>
    internal int Held => Volatile.Read(ref _held);

    /// <summary>Most permits the host held at once since the last <see cref="Reset" />.</summary>
    internal int Peak => Volatile.Read(ref _peak);

    /// <summary>Runs before each entry of the host, with its one-based position since <see cref="Reset" />.</summary>
    internal Func<int, Task>? BeforeEntry { get; set; }

    public async ValueTask<IScimAdmissionLease> EnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    )
    {
        var entry = Interlocked.Increment(ref _entries);
        if (BeforeEntry is { } before)
        {
            await before(entry);
        }

        var pending = Budget.EnterAsync(use, cancellationToken);
        if (!pending.IsCompleted)
        {
            Interlocked.Increment(ref _waited);
            _queued.Writer.TryWrite(entry);
        }

        return Track(await pending);
    }

    public async ValueTask<IScimAdmissionLease?> TryEnterAsync(
        ScimAdmissionUse use,
        CancellationToken cancellationToken
    )
    {
        Interlocked.Increment(ref _attempts);

        return await Budget.TryEnterAsync(use, cancellationToken) is { } lease
            ? Track(lease)
            : null;
    }

    /// <summary>Waits for a signal of a request in flight; fails if the request ends without giving it.</summary>
    internal static async Task ReachedAsync(
        Task signal,
        Task request
    )
    {
        if (await Task.WhenAny(signal, request) != signal)
        {
            await request;
            throw new InvalidOperationException("The request ended before it gave the expected signal.");
        }

        await signal;
    }

    /// <summary>Forgets what the arrangement of a test asked for.</summary>
    internal void Reset()
    {
        lock (_gate)
        {
            _entries = 0;
            _attempts = 0;
            _waited = 0;
            _peak = _held;
        }
    }

    /// <summary>Completes once one more entry of the host waits in the queue.</summary>
    internal Task QueuedAsync(
        CancellationToken cancellationToken
    ) => _queued
        .Reader
        .ReadAsync(cancellationToken)
        .AsTask();

    /// <summary>Completes once the host returned one more permit.</summary>
    internal Task ReleasedAsync(
        CancellationToken cancellationToken
    ) => _released
        .Reader
        .ReadAsync(cancellationToken)
        .AsTask();

    private Lease Track(
        IScimAdmissionLease lease
    )
    {
        lock (_gate)
        {
            _held++;
            _peak = Math.Max(_peak, _held);
        }

        return new Lease(this, lease);
    }

    private void Return(
        IScimAdmissionLease lease
    )
    {
        lock (_gate)
        {
            _held--;
        }

        lease.Dispose();
        _released.Writer.TryWrite(0);
    }

    private sealed class Lease : IScimAdmissionLease
    {
        private readonly ScimAdmissionProbe _probe;
        private IScimAdmissionLease? _lease;

        internal Lease(
            ScimAdmissionProbe probe,
            IScimAdmissionLease lease
        )
        {
            _probe = probe;
            _lease = lease;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _lease, null) is { } lease)
            {
                _probe.Return(lease);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
