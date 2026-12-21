namespace Doka.Scim.Protocol.Delivery;

/// <summary>
///     Open messages on one registered application delivery pipeline, including earlier mapping generations.
/// </summary>
/// <param name="Pending">Messages awaiting a delivery attempt.</param>
/// <param name="Claimed">Messages currently recorded as claimed by a worker.</param>
/// <param name="Blocked">Messages that require corrective action.</param>
/// <param name="Unknown">Messages whose delivery outcome is uncertain.</param>
/// <param name="Attempts">Sum of all recorded attempts on the currently open messages.</param>
/// <param name="OldestAge">Age since creation of the oldest open message, or null when the pipeline is empty.</param>
[PublicAPI]
public sealed record ScimDeliveryBacklog(
    long Pending,
    long Claimed,
    long Blocked,
    long Unknown,
    long Attempts,
    TimeSpan? OldestAge
)
{
    /// <summary>Total number of open messages across the four states.</summary>
    public long Open => checked(Pending + Claimed + Blocked + Unknown);
}
