namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Authoritative enterprise service routing for an already scoped, readable set of EndpointApp
/// references.</summary>
[PublicAPI]
public interface IScimEnterpriseEndpointResolver
{
    /// <summary>
    ///     Resolves the current service assignment using only live authorized applications. Retained references to
    ///     deleted targets convey no grant.
    /// </summary>
    Task<ScimEnterpriseEndpoints?> ResolveAsync(
        DbContext context,
        ScimProvisioningScope scope,
        string deviceId,
        IReadOnlyList<string> endpointApplicationIds,
        CancellationToken cancellationToken
    );
}
