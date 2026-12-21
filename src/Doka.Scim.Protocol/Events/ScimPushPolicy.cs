namespace Doka.Scim.Protocol.Events;

/// <summary>Trusted versioned binding shared by all hosts participating in a push installation.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimPushPolicy(
    string InstallationId,
    string ReceiverCapacityId,
    string Revision
)
{
    /// <summary>Maximum simultaneously owned HTTP attempts to this configured receiver connection.</summary>
    public int ReceiverLimit { get; init; } = 4;

    /// <summary>Maximum simultaneously owned HTTP attempts in the coordinated installation.</summary>
    public int InstallationLimit { get; init; } = 32;

    /// <summary>Budget for one actual transmission, including receipt and verification of its acknowledgment.</summary>
    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Initial regular backoff window after the first failed attempt.</summary>
    public TimeSpan InitialWindow { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Maximum regular backoff window.</summary>
    public TimeSpan MaximumWindow { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Multiplies the regular window after each failed attempt.</summary>
    public decimal GrowthFactor { get; init; } = 2m;

    /// <summary>Lower relative bound of the uniformly sampled regular delay.</summary>
    public decimal JitterMinimum { get; init; } = 0.5m;

    /// <summary>Upper relative bound of the uniformly sampled regular delay.</summary>
    public decimal JitterMaximum { get; init; } = 1m;

    /// <summary>Honors a valid receiver minimum in addition to the regular delay.</summary>
    public bool HonorRetryAfter { get; init; } = true;

    /// <summary>
    ///     Previous coordinated installation identities whose active physical attempts still count after a move.
    /// </summary>
    public IReadOnlyList<string> PreviousInstallations { get; init; } = [];

    /// <summary>Previous shared receiver groups whose live attempts count after a capacity merge.</summary>
    public IReadOnlyList<string> PreviousReceiverGroups { get; init; } = [];

    /// <summary>Optional finite attempt budget, including the first actual attempt.</summary>
    public int? MaximumAttempts { get; init; }

    /// <summary>Optional finite wall-clock budget since the initial attempt.</summary>
    public TimeSpan? RetryBudget { get; init; }

    /// <summary>
    ///     Allows retransmission following an uncertain response if the peer agreement guarantees idempotent reception.
    /// </summary>
    public bool ReplayUnknownOutcome { get; init; }

    /// <summary>
    ///     Requires earlier deliveries in the entire feed to be acknowledged before another can be attempted.
    /// </summary>
    public bool SerializeFeed { get; init; }

    /// <summary>Validates clock, cap and finite-limit invariants before reserving delivery capacity.</summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrEmpty(InstallationId);
        ArgumentException.ThrowIfNullOrEmpty(ReceiverCapacityId);
        ArgumentException.ThrowIfNullOrEmpty(Revision);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ReceiverLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(InstallationLimit);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(AttemptTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(InitialWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumWindow, InitialWindow);
        if (GrowthFactor <= 1m
            || JitterMinimum <= 0m
            || JitterMinimum >= JitterMaximum
            || JitterMaximum > 1m
            || PreviousInstallations.Any(string.IsNullOrWhiteSpace)
            || PreviousReceiverGroups.Any(string.IsNullOrWhiteSpace)
            || MaximumAttempts is <= 0
            || RetryBudget <= TimeSpan.Zero
            || AttemptTimeout.TotalMilliseconds > uint.MaxValue - 1)
        {
            throw new InvalidOperationException("The push attempt policy is outside the supported range.");
        }
    }

    /// <summary>Computes the capped regular window without exponential overflow.</summary>
    public TimeSpan Window(
        int attempt
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(attempt);
        var maximum = (decimal)MaximumWindow.Ticks;
        var window = (decimal)InitialWindow.Ticks;
        var factor = Math.Min(maximum, GrowthFactor);
        for (var power = attempt - 1; power > 0 && window < maximum; power >>= 1)
        {
            if ((power & 1) != 0)
            {
                window = window >= maximum / factor
                    ? maximum
                    : window * factor;
            }

            factor = factor >= maximum / factor
                ? maximum
                : factor * factor;
        }

        return TimeSpan.FromTicks((long)decimal.Ceiling(window));
    }
}
