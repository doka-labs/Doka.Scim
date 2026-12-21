namespace Doka.Scim.Protocol.Events;

/// <summary>Stable identity and provenance of a resource change in its database transaction.</summary>
[PublicAPI]
public sealed record ScimPublicationChange(
    ScimProvisioningScope Scope,
    ScimResourceTypeDefinition Type,
    string Id,
    string Method,
    string Transaction,
    long Revision,
    DateTimeOffset Occurred,
    IReadOnlyList<string> ChangedPaths
)
{
    /// <summary>
    ///     Gets the configured channels that may read a changed field, or null when the change exists for every
    ///     channel granted the resource type, as a create, a delete or a write that names no channel.
    /// </summary>
    internal IReadOnlyCollection<string>? Readers { get; init; }

    internal bool SharesInventoryWith(
        ScimProvisioningScope recipient
    ) => Scope.TenantId == recipient.TenantId && Scope.SourceId == recipient.SourceId;
}
