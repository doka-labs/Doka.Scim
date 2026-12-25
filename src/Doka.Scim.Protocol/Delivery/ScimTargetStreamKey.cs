namespace Doka.Scim.Protocol.Delivery;

/// <summary>Identifies the ordered deliveries of one object to one target.</summary>
/// <param name="Tenant">The authorized tenant.</param>
/// <param name="Source">The authorized source inventory.</param>
/// <param name="Target">The recipient of the deliveries.</param>
/// <param name="Mapping">The field ownership mapping.</param>
/// <param name="ResourceType">The type of the object, or the account kind of an account projection.</param>
/// <param name="ResourceId">The identifier of the object.</param>
/// <param name="ContributionBaseSource">
///     The base source of a private contribution, or null for the deliveries of the object itself.
/// </param>
[PublicAPI]
public sealed record ScimTargetStreamKey(
    string Tenant,
    string Source,
    string Target,
    string Mapping,
    string ResourceType,
    string ResourceId,
    string? ContributionBaseSource = null
);
