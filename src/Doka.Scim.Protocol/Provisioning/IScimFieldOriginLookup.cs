namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Reads which fields of the stored resources hold a value that a given channel wrote.</summary>
/// <remarks>
///     The store records for each field the channel that wrote its current value. The complete run of an extra file
///     source clears the fields whose origin is that file on the resources the file no longer lists.
/// </remarks>
internal interface IScimFieldOriginLookup
{
    /// <summary>Lists the resources of the type in the scope that carry a field written by the channel.</summary>
    /// <param name="scope">The inventory of the channel.</param>
    /// <param name="type">The resource type.</param>
    /// <param name="channelId">The id of the configured channel.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Each such resource with the SCIM PATCH paths of the fields the channel wrote.</returns>
    Task<IReadOnlyList<ScimFieldOrigins>> ListAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string channelId,
        CancellationToken cancellationToken
    );
}
