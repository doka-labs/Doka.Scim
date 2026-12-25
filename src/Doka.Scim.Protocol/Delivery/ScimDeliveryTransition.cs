namespace Doka.Scim.Protocol.Delivery;

/// <summary>One recorded state of a delivery message.</summary>
/// <param name="State">Name of the state the message entered.</param>
/// <param name="Attempts">Attempts started so far, including one this transition started.</param>
/// <param name="Reason">Reason of the last outcome that did not confirm the message, if any.</param>
/// <param name="OutcomeUncertain">Whether an earlier attempt may have taken effect without a confirmation.</param>
/// <param name="Occurred">Time the state was stored.</param>
[PublicAPI]
public sealed record ScimDeliveryTransition(
    string State,
    int Attempts,
    string? Reason,
    bool OutcomeUncertain,
    DateTimeOffset Occurred
);
