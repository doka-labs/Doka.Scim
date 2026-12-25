namespace Doka.Scim.Protocol.Delivery;

/// <summary>
///     The target a dispatcher serves and the message its latest pass worked on. It names identifiers only, never
///     released values, so a host may log it.
/// </summary>
/// <param name="Target">Registered name of the target.</param>
/// <param name="Mapping">Registered name of the mapping.</param>
/// <param name="MessageId">Message the latest pass claimed or blocked, or null when it reached none.</param>
/// <param name="OperationId">SCIM operation that staged this message, or null when the pass reached none.</param>
[PublicAPI]
public sealed record ScimDeliverySubject(
    string Target,
    string Mapping,
    string? MessageId = null,
    string? OperationId = null
);
