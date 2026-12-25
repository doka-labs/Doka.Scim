namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    // WHY: A waiting search is only visible in the shared rate storage. The probe observes every committed exchange
    // of the hosts under test, so a test can wait for the commit that changes the queue instead of polling the
    // database on a timer.
    private sealed class QueueProbe
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, (long Stamp, int Waiting)> _queues = new(StringComparer.Ordinal);
        private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _stamp;

        internal IScimSearchRateStorage Observe(
            IScimSearchRateStorage storage
        ) => new Store(storage, this);

        internal async Task WaitForAsync(
            int expected,
            CancellationToken cancellationToken
        )
        {
            while (true)
            {
                Task changed;
                lock (_gate)
                {
                    if (_queues.Values.Sum(queue => queue.Waiting) == expected)
                    {
                        return;
                    }

                    changed = _changed.Task;
                }

                await changed.WaitAsync(cancellationToken);
            }
        }

        /// <summary>Waits until a host commits another exchange, such as the next look of a waiter.</summary>
        internal async Task NextExchangeAsync(
            CancellationToken cancellationToken
        )
        {
            Task changed;
            lock (_gate)
            {
                changed = _changed.Task;
            }

            await changed.WaitAsync(cancellationToken);
        }

        private void Publish(
            long stamp,
            Dictionary<string, string?> committed
        )
        {
            TaskCompletionSource changed;
            lock (_gate)
            {
                foreach (var (key, payload) in committed)
                {
                    var isQueue = payload is not null && payload.StartsWith('[');
                    if (!isQueue
                        && (payload is not null || !_queues.ContainsKey(key)))
                    {
                        continue;
                    }

                    // WHY: Storage serializes exchanges, but two hosts may report their commits out of order; the
                    // stamp taken inside the exchange keeps the later commit.
                    if (_queues.TryGetValue(key, out var known)
                        && known.Stamp > stamp)
                    {
                        continue;
                    }

                    _queues[key] = (stamp, isQueue
                        ? Assert
                            .IsType<JsonNode>(
                                JsonNode.Parse(Assert.IsType<string>(payload, exactMatch: false)),
                                exactMatch: false)
                            .AsArray()
                            .Count
                        : 0);
                }

                changed = _changed;
                _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            changed.SetResult();
        }

        private sealed class Store : IScimSearchRateStorage
        {
            private readonly QueueProbe _probe;
            private readonly IScimSearchRateStorage _storage;

            internal Store(
                IScimSearchRateStorage storage,
                QueueProbe probe
            )
            {
                _storage = storage;
                _probe = probe;
            }

            public async Task<T> ExchangeAsync<T>(
                IReadOnlyList<string> partitions,
                Func<IDictionary<string, string?>, T> exchange,
                CancellationToken cancellationToken
            )
            {
                var stamp = 0L;
                Dictionary<string, string?> committed = [];
                var value = await _storage.ExchangeAsync(
                    partitions,
                    state =>
                    {
                        var result = exchange(state);
                        stamp = Interlocked.Increment(ref _probe._stamp);
                        committed = new Dictionary<string, string?>(state, StringComparer.Ordinal);

                        return result;
                    },
                    cancellationToken);

                _probe.Publish(stamp, committed);

                return value;
            }
        }
    }
}
