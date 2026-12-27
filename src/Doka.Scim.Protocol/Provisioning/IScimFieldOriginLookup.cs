namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Reads which fields of the stored resources hold a value that a given channel wrote.</summary>
/// <remarks>
///     The store records for each field the channel that wrote its current value. The complete run of an extra file
///     source plans the removal of its fields from this list; the store checks the origin again when it writes.
/// </remarks>
internal interface IScimFieldOriginLookup
{
    /// <summary>Lists the resources of the type in the scope that carry a field written by the channel.</summary>
    /// <param name="scope">The inventory of the channel.</param>
    /// <param name="type">The resource type.</param>
    /// <param name="channelId">The id of the configured channel.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Each such resource with the fields the channel wrote.</returns>
    Task<IReadOnlyList<ScimFieldOrigins>> ListAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string channelId,
        CancellationToken cancellationToken
    );
}
