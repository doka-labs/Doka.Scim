namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Executes a relational search inside the caller's authorized resource inventory.</summary>
[PublicAPI]
public interface IScimIdentitySearch
{
    /// <summary>Applies scope, visibility, filtering and ordering before counting or paging.</summary>
    Task<ScimIdentityPage> SearchAsync(
        ScimIdentitySearchRequest request,
        CancellationToken cancellationToken
    );
}
