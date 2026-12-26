namespace Doka.Scim.Protocol.Search;

internal sealed partial class ScimSearchRateAttempt
{
    private static readonly TimeSpan s_poll = TimeSpan.FromMilliseconds(10);
    private readonly string _aggregate;
    private readonly string _candidateAggregate;
    private readonly string _candidateClient;
    private readonly string _candidateConfiguration;
    private readonly int _candidates;
    private readonly string _client;
    private readonly string _clientDomain;
    private readonly TimeProvider _clock;
    private readonly string _configuration;
    private readonly string _contract;
    private readonly Guid _id = Guid.NewGuid();
    private readonly string _knownAggregate;
    private readonly string _knownClient;
    private readonly ScimSearchRateOptions _options;
    private readonly string _queue;
    private readonly IScimSearchRateStorage _storage;
    private readonly ScimSearchQueueWatch _watch;
    private readonly int _weight;
    private int _corrected;
    private ScimSearchRateTicket? _debit;
    private long _entered;
    private bool _queued;

    internal ScimSearchRateAttempt(
        ScimSearchRateOptions options,
        IScimSearchRateStorage storage,
        ScimProvisioningScope scope,
        int weight,
        TimeProvider clock,
        int candidates = 0
    )
    {
        _options = options;
        _storage = storage;
        _watch = ScimSearchQueueWatch.For(storage);
        _weight = weight;
        _candidates = candidates;
        _clock = clock;
        var instance = options.InstanceBudgets
            ? options.Instance
            : null;

        _client = Key("client", options.Installation, instance, scope.TenantId, scope.SourceId, scope.ActorId);
        _clientDomain = Key("registered-client", options.Installation, scope.TenantId, scope.SourceId, scope.ActorId);
        _candidateConfiguration = Key("password-configuration", options.Installation);
        _candidateClient = Key(
            "password-client",
            options.Installation,
            instance,
            scope.TenantId,
            scope.SourceId,
            scope.ActorId);

        _candidateAggregate = Key("password-aggregate", options.Installation, instance);
        _aggregate = Key("aggregate", options.Installation, instance);
        _knownClient = Key("used", _client);
        _knownAggregate = Key("used", _aggregate);
        _configuration = Key("configuration", options.Installation);
        _contract = Key(
            JsonSerializer.Serialize(
                new
                {
                    options.InstanceBudgets,
                    options.InstanceQueue,
                    options.Acquisition,
                    options.AllowWaiting,
                    options.NewestFirst,
                    options.QueueCapacity,
                    options.MaximumWait,
                    options.Aggregate,
                }));

        _queue = Key(
            "waiting",
            options.Installation,
            options.InstanceQueue || options.InstanceBudgets
                ? options.Instance
                : null);
    }

    internal bool EnteredQueueOrCharged => _queued
        || _debit is { ClientCharged: true } or { AggregateCharged: true } or { CandidatesCharged: true };

    internal async Task<bool> AcquireAsync(
        Func<CancellationToken, Task<bool>> reauthorize,
        CancellationToken cancellationToken
    )
    {
        var config = _options;
        var client = _weight > 0 && config.Acquisition != ScimSearchRateAcquisition.InstallationOnly;
        var aggregate = _weight > 0 && config.Acquisition != ScimSearchRateAcquisition.ClientOnly;
        if (_weight < 0
            || (_weight == 0 && _candidates <= 0)
            || (client && _weight > config.Client.Capacity)
            || (aggregate && _weight > config.Aggregate.Capacity))
        {
            throw new InvalidOperationException("The configured request cost exceeds the active budget contract.");
        }

        var partitions = Partitions(client, aggregate);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_queued
                    && !await reauthorize(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Forbidden,
                        null,
                        "The search authorization changed while waiting.");
                }

                var result = await _storage
                    .ExchangeAsync(
                        partitions,
                        state => Decide(
                            state,
                            client,
                            aggregate,
                            _clock.GetUtcNow()
                                .UtcTicks),
                        cancellationToken)
                    .ConfigureAwait(false);

                _debit = result.Ticket;
                if (result.Decision != ScimSearchRateDecision.Waiting)
                {
                    _queued = false;

                    return result.Decision == ScimSearchRateDecision.Acquired
                        && (result.Ticket.Wait == 0 || Remaining(result.Ticket) > TimeSpan.Zero);
                }

                _queued = true;
                var remaining = Remaining(result.Ticket);
                if (remaining > TimeSpan.Zero)
                {
                    await Task
                        .Delay(
                            remaining < s_poll
                                ? remaining
                                : s_poll,
                            _clock,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (_queued)
            {
                await _storage
                    .ExchangeAsync(
                        [_queue],
                        state =>
                        {
                            var queue = ReadQueue(state);
                            queue.RemoveAll(item => item.Id == _id);
                            SaveQueue(state, queue);

                            return true;
                        },
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    internal async Task CorrectAsync(
        CancellationToken cancellationToken
    )
    {
        if (_debit is not { } debit
            || Interlocked.Exchange(ref _corrected, 1) != 0)
        {
            return;
        }

        var keys = new List<string>(3) { _configuration };
        if (debit.ClientCharged)
        {
            keys.Add(_client);
        }

        if (debit.AggregateCharged)
        {
            keys.Add(_aggregate);
        }

        await _storage
            .ExchangeAsync(
                keys,
                state =>
                {
                    var now = _clock.GetUtcNow()
                        .UtcTicks;

                    if (state[_configuration] is not { } config
                        || JsonSerializer.Deserialize<Policy>(config)
                            ?.Revision
                        != _options.PolicyRevision)
                    {
                        return false;
                    }

                    foreach (var key in keys.Where(key => key != _configuration))
                    {
                        if (state[key] is not { } prior)
                        {
                            continue;
                        }

                        var existing = JsonSerializer.Deserialize<ScimSearchCredit>(prior);
                        var desired = key == _client
                            ? _options.Client
                            : _options.Aggregate;

                        if (existing?.Budget != desired)
                        {
                            continue;
                        }

                        var credit = ScimSearchCredit.Open(prior, desired, now, _options.PolicyRevision, 0);
                        credit.Credit(
                            _weight,
                            key == _client
                                ? debit.ClientSegment
                                : debit.AggregateSegment);

                        state[key] = JsonSerializer.Serialize(credit);
                    }

                    return true;
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Lists the storage partitions one exchange reads and writes for the budgets it charges.</summary>
    private List<string> Partitions(
        bool client,
        bool aggregate
    )
    {
        var config = _options;
        var partitions = new List<string>(4) { _configuration };
        if (client)
        {
            partitions.Add(_client);
            partitions.Add(_clientDomain);
            partitions.Add(_knownClient);
        }

        if (aggregate)
        {
            partitions.Add(_aggregate);
            partitions.Add(_knownAggregate);
        }

        if (_candidates > 0)
        {
            if (_candidates > config.CandidateClient.Capacity
                || _candidates > config.CandidateAggregate.Capacity)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "The configured candidate capacity cannot admit this filter.");
            }

            partitions.AddRange(
            [
                _candidateConfiguration, _candidateClient, _candidateAggregate, Key("used", _candidateClient),
                Key("used", _candidateAggregate),
            ]);
        }

        if (config.AllowWaiting)
        {
            partitions.Add(_queue);
        }

        return partitions;
    }

    // WHY: Only the monotonic clock of the waiting host measures the wait; setting the wall clock must neither
    // extend nor shorten it.
    private TimeSpan Remaining(
        ScimSearchRateTicket ticket
    ) => TimeSpan.FromTicks(ticket.Wait) - _clock.GetElapsedTime(_entered);

    private ScimSearchRateTicket ServedNext(
        List<ScimSearchRateTicket> queue
    ) => _options.NewestFirst
        ? queue[^1]
        : queue[0];

    private List<ScimSearchRateTicket> ReadQueue(
        IDictionary<string, string?> state
    ) => state[_queue] is { } bytes
        ? JsonSerializer.Deserialize<List<ScimSearchRateTicket>>(bytes)
        ?? throw new InvalidOperationException("The rate queue is unavailable.")
        : [];

    private void SaveQueue(
        IDictionary<string, string?> state,
        List<ScimSearchRateTicket> queue
    ) => state[_queue] = queue.Count == 0
        ? null
        : JsonSerializer.Serialize(queue);

    private static string Key(
        params string?[] parts
    ) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(parts)));

    /// <summary>The budgets one exchange charges, at the time and in the budget domain it runs in.</summary>
    private readonly record struct Charging(
        bool UseClient,
        bool UseAggregate,
        long Now,
        long DomainRevision
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Policy(
        long Revision,
        string Shape,
        bool Local,
        long DomainRevision
    );
}
