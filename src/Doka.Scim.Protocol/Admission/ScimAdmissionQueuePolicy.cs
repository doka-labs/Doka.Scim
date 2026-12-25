namespace Doka.Scim.Protocol.Admission;

/// <summary>The wait queue in force for one admission budget, for operational diagnosis.</summary>
/// <param name="Capacity">Maximum number of queued callers.</param>
/// <param name="IsExplicit">
///     Whether <see cref="ScimAdmissionOptions.QueueCapacity" /> sets the limit; otherwise it follows the active
///     capacity.
/// </param>
/// <param name="NewestFirst">Whether the most recent waiter is served first.</param>
/// <param name="MaximumWait">The longest wait of a caller that enters the queue now.</param>
[PublicAPI]
public sealed record ScimAdmissionQueuePolicy(
    int Capacity,
    bool IsExplicit,
    bool NewestFirst,
    TimeSpan MaximumWait
)
{
    /// <summary>Returns the queue the options enable, or null when callers may not wait.</summary>
    internal static ScimAdmissionQueuePolicy? From(
        ScimAdmissionOptions options
    ) => options.AllowWaiting
        ? new ScimAdmissionQueuePolicy(
            options.EffectiveQueueCapacity,
            options.QueueCapacity is not null,
            options.NewestFirst,
            options.MaximumWait)
        : null;
}
