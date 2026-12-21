namespace Doka.Scim.Protocol.Delivery;

/// <summary>
///     Independent operator notification channel, deduplicated and fenced by incident id and notice revision.
/// </summary>
[PublicAPI]
public interface IScimIncidentSink
{
    /// <summary>
    ///     Returns true only after durable acceptance of this notice. Delivery is independent of the affected target
    ///     stream.
    /// </summary>
    Task<bool> NotifyAsync(
        ScimIncidentNotice notice,
        CancellationToken cancellationToken
    );
}
