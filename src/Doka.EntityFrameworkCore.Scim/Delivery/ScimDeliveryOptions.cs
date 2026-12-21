namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Bounded delivery, crash recovery and retention policy for one recipient.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimDeliveryOptions
{
    /// <summary>Total started attempts for the same intent, including the first.</summary>
    public int Attempts { get; init; } = 5;

    /// <summary>Budget from the start of the first target attempt.</summary>
    public TimeSpan Budget { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Lease length for a claimed attempt. An expired lease leaves its outcome unknown.</summary>
    public TimeSpan Lease { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Initial positive retry delay. Exponential backoff uses bounded jitter.</summary>
    public TimeSpan Backoff { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Maximum jittered retry delay, before a receiver's minimum.</summary>
    public TimeSpan MaximumBackoff { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Maximum concurrently claimed operations in this target inventory.</summary>
    public int Parallelism { get; init; } = 1;

    /// <summary>Additional retention of approved values after confirmed target completion.</summary>
    public TimeSpan PayloadRetention { get; init; }

    /// <summary>Retention of completed historical evidence after target completion.</summary>
    public TimeSpan HistoryRetention { get; init; } = TimeSpan.FromDays(90);

    /// <summary>Version of the host's currently authorized delivery and incident policy.</summary>
    public string PolicyRevision { get; init; } = "1";

    /// <summary>Enables automatic recovery of access-sensitive blockers when the receiver proves its
    /// capabilities.</summary>
    public bool AutomaticRecovery { get; init; } = true;

    /// <summary>
    ///     Preferred safe automatic method when blocked ordinary evidence permits both reconciliation and exact
    ///     redelivery.
    /// </summary>
    public ScimRepairMethod AutomaticRepairMethod { get; init; } = ScimRepairMethod.Reconcile;

    /// <summary>Additional initial notification delay. Zero publishes immediately.</summary>
    public TimeSpan InitialNoticeDelay { get; init; }

    /// <summary>Also issues a correlated notice for each additional blocked access-sensitive effect in the same
    /// incident.</summary>
    public bool NotifyEachAffectedEffect { get; init; }

    /// <summary>Elapsed time from first detection to the first high-priority notification.</summary>
    public TimeSpan Escalation { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Reminder cadence anchored to the first escalation.</summary>
    public TimeSpan Reminder { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>
    ///     Requires additional host acknowledgement after proven technical recovery before publishing the all-clear
    ///     notice.
    /// </summary>
    public bool ManualClearance { get; init; }

    /// <summary>
    ///     Optional maximum age for ordinary work, anchored to its original creation time. Expiry requests safe
    ///     reconciliation.
    /// </summary>
    public TimeSpan? MaximumAge { get; init; }

    /// <summary>Ordinary payload retention following proven safe supersession or cancellation.</summary>
    public TimeSpan RetiredPayloadRetention { get; init; }

    /// <summary>Metadata retention after the durable safety proof for supersession or cancellation.</summary>
    public TimeSpan RetiredHistoryRetention { get; init; } = TimeSpan.FromDays(90);

    internal void Validate()
    {
        if (AutomaticRepairMethod is not (ScimRepairMethod.Reconcile or ScimRepairMethod.Redeliver)
            || Attempts < 1
            || Parallelism < 1
            || Lease <= TimeSpan.Zero
            || Budget <= TimeSpan.Zero
            || Backoff <= TimeSpan.Zero
            || string.IsNullOrWhiteSpace(PolicyRevision)
            || InitialNoticeDelay < TimeSpan.Zero
            || Escalation <= TimeSpan.Zero
            || Reminder <= TimeSpan.Zero
            || MaximumAge <= TimeSpan.Zero
            || RetiredPayloadRetention < TimeSpan.Zero
            || RetiredHistoryRetention <= TimeSpan.Zero
            || MaximumBackoff < Backoff
            || PayloadRetention < TimeSpan.Zero
            || HistoryRetention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(Attempts), "Invalid target delivery policy.");
        }
    }
}
