namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Reads the store revisions of the resources of one type.</summary>
/// <remarks>
///     The complete run of a main file source plans its removals on these revisions. The version a channel reads would
///     not do, because it leaves out changes of attributes the channel cannot see.
/// </remarks>
internal interface IScimResourceRevisionLookup
{
    /// <summary>Lists the revision of every resource of the type in the scope by its SCIM id.</summary>
    /// <param name="scope">The inventory of the channel.</param>
    /// <param name="type">The resource type.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyDictionary<string, long>> ListAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    );
}
