namespace Doka.Scim.Protocol.Search;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ScimSearchCredit
{
    public required ScimSearchRateBudget Budget { get; set; }
    public long Revision { get; set; }
    public long Time { get; set; }
    public decimal Units { get; set; }
    public SortedDictionary<long, int> Segments { get; set; } = [];

    private bool IsWindow
        => Budget.Algorithm is ScimSearchRateAlgorithm.FixedWindow or ScimSearchRateAlgorithm.SlidingWindow;

    private long Segment => Time
        / (Budget.Algorithm == ScimSearchRateAlgorithm.SlidingWindow
            ? Budget.Period.Ticks / Budget.Segments
            : Budget.Period.Ticks);

    internal static ScimSearchCredit Open(
        string? payload,
        ScimSearchRateBudget budget,
        long now,
        long revision,
        long domainRevision
    )
    {
        var state = payload is null
            ? null
            : JsonSerializer.Deserialize<ScimSearchCredit>(payload)
            ?? throw new InvalidOperationException("The budget state is unavailable.");

        if (state is null
            || state.Revision < domainRevision)
        {
            var conservative = domainRevision > 0;
            var fresh = new ScimSearchCredit
            {
                Budget = budget,
                Revision = revision,
                Time = now,
                Units = (decimal)(conservative
                        ? 0
                        : budget.InitialCredit ?? budget.Capacity)
                    * budget.Period.Ticks,
            };

            if (conservative && fresh.IsWindow)
            {
                fresh.Segments[fresh.Segment] = budget.Capacity;
            }

            return fresh;
        }

        state.Budget.Validate();
        if (state.Time < 0
            || state.Time > DateTimeOffset.MaxValue.UtcTicks
            || state.Units < 0
            || state.Units > (decimal)state.Budget.Capacity * state.Budget.Period.Ticks
            || state.Segments.Any(item => item.Key > state.Segment || item.Value < 0)
            || state.Segments.Values.Sum(value => (long)value) > state.Budget.Capacity)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The persisted search rate budget cannot be verified.");
        }

        if (state.Revision > revision
            || (state.Revision == revision && state.Budget != budget))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The temporal budget configuration is inconsistent.");
        }

        state.Revision = revision;
        state.Advance(now);
        if (state.Budget != budget)
        {
            var remaining = Math.Min(budget.Capacity, state.Available());
            state.Budget = budget;
            state.Units = (decimal)budget.Period.Ticks * remaining;
            state.Segments.Clear();
            if (state.IsWindow
                && remaining < budget.Capacity)
            {
                state.Segments[state.Segment] = budget.Capacity - remaining;
            }
        }

        return state;
    }

    private void Advance(
        long now
    )
    {
        if (now <= Time)
        {
            return;
        }

        var previous = Time;
        var period = Budget.Period.Ticks;
        if (IsWindow)
        {
            Time = now;
            var first = Segment
                - (Budget.Algorithm == ScimSearchRateAlgorithm.SlidingWindow
                    ? Budget.Segments
                    : 1)
                + 1;

            foreach (var old in Segments
                .Keys
                .TakeWhile(key => key < first)
                .ToArray())
            {
                Segments.Remove(old);
            }

            return;
        }

        var elapsed = now - previous;
        if (Budget.Algorithm == ScimSearchRateAlgorithm.DiscreteTokenBucket)
        {
            elapsed = elapsed / period * period;
        }

        Time = previous + elapsed;
        Units = Math.Min((decimal)Budget.Capacity * period, Units + (decimal)Budget.Replenishment * elapsed);
    }

    internal int Available() => IsWindow
        ? Budget.Capacity - Segments.Values.Sum()
        : (int)(Units / Budget.Period.Ticks);

    internal long Debit(
        int weight
    )
    {
        if (IsWindow)
        {
            Segments[Segment] = checked(Segments.GetValueOrDefault(Segment) + weight);
            return Segment;
        }

        Units -= (decimal)weight * Budget.Period.Ticks;

        return -1;
    }

    internal void Credit(
        int weight,
        long segment
    )
    {
        if (IsWindow)
        {
            if (Segments.TryGetValue(segment, out var spent))
            {
                Segments[segment] = Math.Max(0, spent - weight);
            }

            return;
        }

        Units = Math.Min((decimal)Budget.Capacity * Budget.Period.Ticks, Units + (decimal)weight * Budget.Period.Ticks);
    }
}
