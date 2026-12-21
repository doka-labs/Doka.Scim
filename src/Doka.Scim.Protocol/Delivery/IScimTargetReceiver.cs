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
    Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        IReadOnlyList<string> fields,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Applies the immutable message under target-side message deduplication and sequence fencing, and confirms
    ///     only a proven business outcome.
    /// </summary>
    Task<ScimTargetResult> DeliverAsync(
        ScimTargetOperation operation,
        JsonElement values,
        CancellationToken cancellationToken
    );
}
