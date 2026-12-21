namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     A resource store that records, with each write, where a client whose member agreement mirrors responses sent
///     its members, and reads those carriers for its responses.
/// </summary>
/// <remarks>
///     A store implements this interface together with <see cref="IScimResourceService" />. It applies
/// <see cref="ScimProvisioningScope.MemberCarriers" /> of a write in the transaction of that write: it calls
/// <see cref="ScimMemberCarrierWrite.Preserve" /> on the replacement, stores
/// <see cref="ScimMemberCarrierWrite.Fingerprints" /> per resource and client, and counts a changed carrier as a
///     change of the resource, so that its revision advances.
/// </remarks>
[PublicAPI]
public interface IScimMemberCarrierStore
{
    /// <summary>Reads the recorded carriers of one client for resources of one type.</summary>
    /// <param name="scope">The authorized tenant and source.</param>
    /// <param name="type">The resource type.</param>
    /// <param name="clientId">The client whose responses mirror its members.</param>
    /// <param name="resourceIds">The resources the response contains.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ScimMemberCarriers> ReadCarriersAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string clientId,
        IReadOnlyCollection<string> resourceIds,
        CancellationToken cancellationToken
    );
}
