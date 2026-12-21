namespace Doka.Scim.Protocol.Events;

/// <summary>Transport limits and first-ack recovery retention for the installation.</summary>
[PublicAPI]
public sealed class ScimSetTransportOptions
{
    /// <summary>
    ///     Publishes, serves, pushes and recovers Security Event Tokens once the host registers the contracts each
    ///     part needs. Set to false to switch every part off; retention still removes stored tokens.
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Maximum compact SET or poll document size.</summary>
    public int MaximumBytes { get; init; } = 10485760;

    /// <summary>
    ///     Maximum number of items offered in one poll that names maxEvents; a poll without it has no item limit.
    /// </summary>
    public int MaximumItems { get; init; } = 100;

    /// <summary>Negotiated maximum duration of a long poll.</summary>
    public TimeSpan PollTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Additional retention after explicit proof that a receiver original is unnecessary. Positive values require a
    ///     named purpose and consumer policy.
    /// </summary>
    public TimeSpan ReceiverHold { get; init; }

    /// <summary>
    ///     Identifies the authorized investigation or recovery policy when additional receiver retention is configured.
    /// </summary>
    public string? ReceiverHoldPolicy { get; init; }

    /// <summary>Retention of nonessential terminal diagnostics from original completion or acknowledgment.</summary>
    public TimeSpan HistoryLifetime { get; init; } = TimeSpan.FromDays(90);

    /// <summary>Maximum recovery time after first valid acknowledgment.</summary>
    public TimeSpan RecoveryWindow { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Rejects limits and retention settings the transport cannot honor.</summary>
    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumItems);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MaximumItems, int.MaxValue);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(PollTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(RecoveryWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(ReceiverHold, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(HistoryLifetime, TimeSpan.Zero);
        if (ReceiverHold > TimeSpan.Zero)
        {
            ArgumentException.ThrowIfNullOrEmpty(ReceiverHoldPolicy);
        }
    }
}
