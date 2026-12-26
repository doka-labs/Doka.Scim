namespace Doka.Scim.Protocol.Delivery;

/// <summary>Receiver contract for a single explicitly authorized recipient.</summary>
[PublicAPI]
public interface IScimTargetReceiver
{
    /// <summary>
    ///     Whether target-side deduplication and ordering make repeat dispatch safe after an unknown result.
    /// </summary>
    bool CanRepeatUnknown { get; }

    /// <summary>
    ///     Checks current tenant, source, resource, mapping generation, target incarnation, and the complete released
    ///     field list.
    /// </summary>
    /// <remarks>
    ///     An exception, including a timeout of the host's own client, counts as an attempt that sent nothing and is
    ///     repeated within the limits of <c>ScimDeliveryOptions</c>.
    /// </remarks>
    Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Applies the immutable message under target-side message deduplication and sequence fencing, and confirms
    ///     only a proven business outcome.
    /// </summary>
    /// <remarks>
    ///     An exception, including a timeout of the host's own client, is recorded as an unknown outcome. Only the
    ///     cancellation of <paramref name="cancellationToken" /> ends the pass without an outcome; the message then
    ///     stays claimed until its lease ends. One call is one attempt: a client that repeats requests by itself must
    ///     finish within the lease, and its repetitions are not counted against the configured attempts.
    /// </remarks>
    Task<ScimTargetResult> DeliverAsync(
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    );
}
