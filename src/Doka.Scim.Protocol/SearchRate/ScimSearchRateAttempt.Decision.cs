namespace Doka.Scim.Protocol.Search;

internal sealed partial class ScimSearchRateAttempt
{
    private (ScimSearchRateDecision Decision, ScimSearchRateTicket Ticket) Decide(
        IDictionary<string, string?> state,
        bool useClient,
        bool useAggregate,
        long now
    )
    {
        var domainRevision = UpdatePolicies(state);
        var queue = _options.AllowWaiting
            ? ReadQueue(state)
            : [];

        var ticket = queue.Find(item => item.Id == _id) ?? _debit ?? new ScimSearchRateTicket(_id, 0);
        var timestamp = _clock.GetTimestamp();
        _watch.RemoveEnded(_queue, queue, _clock, timestamp);
        var recorded = queue.Exists(item => item.Id == _id);
        if (_queued && (!recorded || Remaining(ticket) <= TimeSpan.Zero))
        {
            return Finish(state, queue, ScimSearchRateDecision.Exhausted, ticket);
        }

        var head = queue.Count == 0
            || (recorded
                ? ServedNext(queue)
                    .Id
                == _id
                : _options.NewestFirst);

        if (head && Charge(state, new Charging(useClient, useAggregate, now, domainRevision), ref ticket))
        {
            return Finish(state, queue, ScimSearchRateDecision.Acquired, ticket);
        }

        if (!_options.AllowWaiting
            || (!recorded && queue.Count >= _options.QueueCapacity))
        {
            return Finish(state, queue, ScimSearchRateDecision.Exhausted, ticket);
        }

        if (!recorded)
        {
            ticket = ticket with { Wait = _options.MaximumWait.Ticks };
            _entered = timestamp;
            _watch.Entered(_queue, _id, timestamp);
            queue.Add(ticket);
        }
        else
        {
            queue[queue.FindIndex(item => item.Id == _id)] = ticket;
        }

        SaveQueue(state, queue);

        return (ScimSearchRateDecision.Waiting, ticket);
    }

    /// <summary>
    ///     Records the current policy of the installation and of the candidate budgets, and returns the revision
    ///     from which the local budget domain counts. Throws when another instance runs a newer or different policy.
    /// </summary>
    private long UpdatePolicies(
        IDictionary<string, string?> state
    )
    {
        var previous = state[_configuration] is { } data
            ? JsonSerializer.Deserialize<Policy>(data)
            : null;

        if (previous?.Revision > _options.PolicyRevision
            || (previous?.Revision == _options.PolicyRevision && previous.Shape != _contract))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The installation search rate policy is inconsistent.");
        }

        var domainRevision = previous is not null && previous.Local != _options.InstanceBudgets
            ? _options.PolicyRevision
            : previous?.DomainRevision ?? 0;

        state[_configuration] = JsonSerializer.Serialize(
            new Policy(_options.PolicyRevision, _contract, _options.InstanceBudgets, domainRevision));

        if (_candidates <= 0)
        {
            return domainRevision;
        }

        var candidateShape = Key(
            JsonSerializer.Serialize(
                new
                {
                    _options.CandidateClient,
                    _options.CandidateAggregate,
                    _options.CandidateOrder,
                }));

        var known = state[_candidateConfiguration] is { } stored
            ? JsonSerializer.Deserialize<Policy>(stored)
            : null;

        if (known?.Revision > _options.PolicyRevision
            || (known?.Revision == _options.PolicyRevision && known.Shape != candidateShape))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The installation candidate rate policy is inconsistent.");
        }

        state[_candidateConfiguration] = JsonSerializer.Serialize(
            new Policy(_options.PolicyRevision, candidateShape, _options.InstanceBudgets, domainRevision));

        return domainRevision;
    }

    /// <summary>
    ///     Charges what the ticket still owes from the client, installation and candidate budgets in the configured
    ///     order. Returns true when every budget the request needs is charged.
    /// </summary>
    private bool Charge(
        IDictionary<string, string?> state,
        Charging charging,
        ref ScimSearchRateTicket ticket
    )
    {
        var (client, aggregate) = OpenSearchCredits(state, charging);
        var clientReady = client is null || ticket.ClientCharged || client.Available() >= _weight;
        var aggregateReady = aggregate is null || ticket.AggregateCharged || aggregate.Available() >= _weight;
        var candidatesReady = true;
        if (_candidates > 0
            && !ticket.CandidatesCharged)
        {
            candidatesReady = ChargeCandidates(state, charging, clientReady && aggregateReady, ref ticket);
        }

        var canDebitSearch = _candidates == 0
            || _options.CandidateOrder == ScimPasswordBudgetOrder.SearchFirst
            || (candidatesReady
                && (_options.CandidateOrder != ScimPasswordBudgetOrder.Atomic || (clientReady && aggregateReady)));

        if (canDebitSearch
            && client is not null
            && !ticket.ClientCharged
            && clientReady
            && (aggregateReady || _options.Acquisition == ScimSearchRateAcquisition.ClientFirst))
        {
            ticket = ticket with
            {
                ClientCharged = true,
                ClientSegment = client.Debit(_weight),
            };
        }

        if (canDebitSearch
            && aggregate is not null
            && !ticket.AggregateCharged
            && aggregateReady
            && (clientReady || _options.Acquisition == ScimSearchRateAcquisition.InstallationFirst))
        {
            ticket = ticket with
            {
                AggregateCharged = true,
                AggregateSegment = aggregate.Debit(_weight),
            };
        }

        if (client is not null)
        {
            state[_client] = JsonSerializer.Serialize(client);
        }

        if (aggregate is not null)
        {
            state[_aggregate] = JsonSerializer.Serialize(aggregate);
        }

        return clientReady && aggregateReady && candidatesReady;
    }

    private (ScimSearchCredit? Client, ScimSearchCredit? Aggregate) OpenSearchCredits(
        IDictionary<string, string?> state,
        Charging charging
    )
    {
        var (useClient, useAggregate, now, domainRevision) = charging;
        if ((useClient && state[_knownClient] is not null && state[_client] is null)
            || (useAggregate && state[_knownAggregate] is not null && state[_aggregate] is null))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "A previously active search rate budget is unavailable.");
        }

        if (useClient)
        {
            state[_knownClient] = "1";
        }

        if (useAggregate)
        {
            state[_knownAggregate] = "1";
        }

        var clientDomainRevision = useClient && state[_clientDomain] is not null
            ? domainRevision
            : 0;

        var client = useClient
            ? ScimSearchCredit.Open(state[_client], _options.Client, now, _options.PolicyRevision, clientDomainRevision)
            : null;

        if (useClient)
        {
            state[_clientDomain] = "1";
        }

        var aggregate = useAggregate
            ? ScimSearchCredit.Open(state[_aggregate], _options.Aggregate, now, _options.PolicyRevision, domainRevision)
            : null;

        return (client, aggregate);
    }

    private bool ChargeCandidates(
        IDictionary<string, string?> state,
        Charging charging,
        bool searchReady,
        ref ScimSearchRateTicket ticket
    )
    {
        var candidateClient = OpenCandidate(state, _candidateClient, _options.CandidateClient, charging);
        var candidateAggregate = OpenCandidate(state, _candidateAggregate, _options.CandidateAggregate, charging);
        var candidatesReady = candidateClient.Available() >= _candidates
            && candidateAggregate.Available() >= _candidates;

        if (candidatesReady && (searchReady || _options.CandidateOrder == ScimPasswordBudgetOrder.CandidatesFirst))
        {
            candidateClient.Debit(_candidates);
            candidateAggregate.Debit(_candidates);
            ticket = ticket with { CandidatesCharged = true };
        }

        state[_candidateClient] = JsonSerializer.Serialize(candidateClient);
        state[_candidateAggregate] = JsonSerializer.Serialize(candidateAggregate);

        return candidatesReady;
    }

    private ScimSearchCredit OpenCandidate(
        IDictionary<string, string?> state,
        string key,
        ScimSearchRateBudget settings,
        Charging charging
    )
    {
        var known = Key("used", key);
        if (state[known] is not null
            && state[key] is null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "A previously active candidate budget is unavailable.");
        }

        state[known] = "1";

        return ScimSearchCredit.Open(
            state[key],
            settings,
            charging.Now,
            _options.PolicyRevision,
            charging.DomainRevision);
    }

    private (ScimSearchRateDecision, ScimSearchRateTicket) Finish(
        IDictionary<string, string?> state,
        List<ScimSearchRateTicket> queue,
        ScimSearchRateDecision decision,
        ScimSearchRateTicket ticket
    )
    {
        if (_options.AllowWaiting)
        {
            queue.RemoveAll(item => item.Id == _id);
            SaveQueue(state, queue);
        }

        return (decision, ticket);
    }
}
