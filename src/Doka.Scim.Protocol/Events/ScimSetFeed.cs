namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Trusted transport scope, feed incarnation and cryptographic principals established outside the request body.
/// </summary>
[PublicAPI]
public sealed record ScimSetFeed(
    ScimProvisioningScope Scope,
    string FeedId,
    string Incarnation,
    string Issuer,
    string Audience,
    string ReceiverId
)
{
    /// <summary>
    ///     Version of the authorized disclosures within this incarnation. Change when released fields, recipients or
    ///     purposes change.
    /// </summary>
    public string? DisclosureRevision { get; init; }
}
